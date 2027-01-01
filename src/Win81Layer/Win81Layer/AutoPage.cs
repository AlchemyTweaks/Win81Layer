#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// "Starts by itself": every place of Windows from which something starts without being asked, in one list, with a switch for each.
// The quick places are there at once, the others come as they are read, and who signed what comes last. When all of it is there,
// nothing runs any more.
internal sealed class AutoPage : ActivityPage
{
	internal const string Title = "Starts by itself";

	private sealed class Part
	{
		internal AutoPlace Place = null!;

		internal List<AutoItem> Items = new List<AutoItem>();

		internal List<string> Unread = new List<string>();

		internal string? Wrong;

		internal bool Read;      // once at least

		internal int Asked;      // how often: a reading that was overtaken by a later one is thrown away

		internal int Came;       // the last of them that is in the list

		internal Action? Then;   // what waits for it

		internal bool Shut;
	}

	private enum Only { All, Unsigned, Missing, Mine, News }

	private readonly Part[] _parts = AutoPlace.All.Select(p => new Part { Place = p }).ToArray();

	private readonly IAutoHost _host;

	private readonly AutoBook _book;

	private readonly AutoList _list;

	private readonly AutoPane _pane;

	private readonly TextBlock _nothing;

	private readonly ToggleButton _hideChip;

	private readonly Dictionary<Only, ToggleButton> _chips = new Dictionary<Only, ToggleButton>();

	// (with the file it was said of: another one in the same place has not been looked at yet)
	private readonly ConcurrentDictionary<string, (AutoFile Of, AutoSign Sign)> _signs = new ConcurrentDictionary<string, (AutoFile, AutoSign)>(StringComparer.OrdinalIgnoreCase);

	private readonly ConcurrentDictionary<string, AutoSays> _says = new ConcurrentDictionary<string, AutoSays>(StringComparer.OrdinalIgnoreCase);

	private readonly ConcurrentDictionary<string, AutoFile> _files = new ConcurrentDictionary<string, AutoFile>(StringComparer.OrdinalIgnoreCase);

	private readonly HashSet<string> _held = new HashSet<string>();      // rows that stay although a filter no longer wants them: they were switched just now

	private readonly HashSet<string> _busy = new HashSet<string>();

	private readonly Stack<(string Key, bool On)> _done = new Stack<(string, bool)>();

	private CancellationTokenSource? _stop;

	private bool _hide = true, _open;

	private Only _only;

	private AutoBook.State? _last;

	private int _ofWindows, _broken;

	private bool _checking;

	internal static IAutoHost? QaHost;

	internal static IAutoDisk? QaDisk;

	internal AutoPage(ActivityWindow w) : base(w)
	{
		_host = QaHost ?? new AutoReal();
		_book = new AutoBook(_host, QaDisk ?? (AppsKept.Qa || ToolRun.Testing ? new Nowhere() : new AutoDisk()));
		_hide = ActivityWindow.Kept("auto.all") != "1";
		HashSet<string> shut = (ActivityWindow.Kept("auto.shut") ?? "").Split(',').ToHashSet();
		foreach (Part p in _parts)
		{
			p.Shut = shut.Contains(p.Place.Where.ToString());
		}
		DockPanel d = Tools();
		_hideChip = Chip(d, "Hide what belongs to Windows", _hide, delegate(bool on)
		{
			_hide = on;
			ActivityWindow.Keep("auto.all", on ? null : "1");
			Filter();
		});
		_hideChip.ToolTip = "Leaves out what carries a valid signature of Microsoft Windows (Ctrl+H)";
		foreach ((Only only, string text, string tip) in new[] { (Only.Unsigned, "Not signed", "Only what has no signature, or one that does not fit (Ctrl+U)"), (Only.Missing, "File is gone", "Only entries whose file is not there any more (Ctrl+M)"), (Only.Mine, "Changed here", "Only what was switched here; each can be put back"), (Only.News, "New", "Only what has come or changed since the saved state") })
		{
			Only which = only;
			ToggleButton b = _chips[only] = Chip(d, text, false, on => { _only = on ? which : Only.All; Filter(); });
			b.ToolTip = tip;
		}
		_chips[Only.Mine].Visibility = _chips[Only.News].Visibility = Visibility.Collapsed;   // (until there is one)
		Button more = null!;
		more = Tool(d, 0xE712, "Save, compare and more", () => More(more), right: true);
		_list = new AutoList(Pal) { Margin = Edge, See = See, Toggled = i => Turn(i, !i.On), Folded = Fold, Chosen = Chosen, Opened = delegate { Details(!_open); }, Menu = Menu };
		SetRow(_list, 1);
		Children.Add(_list);
		_pane = new AutoPane(w) { Visibility = Visibility.Collapsed, Sum = _host.Sum, Closed = delegate { Details(false); _list.Focus(); } };
		SetRow(_pane, 1);
		Children.Add(_pane);
		_nothing = w.Text("", 13.5, Pal.Ink2);
		(_nothing.HorizontalAlignment, _nothing.VerticalAlignment, _nothing.Visibility, _nothing.IsHitTestVisible) = (HorizontalAlignment.Center, VerticalAlignment.Center, Visibility.Collapsed, false);
		SetRow(_nothing, 1);
		Children.Add(_nothing);
		SizeChanged += delegate { Lay(); };
		Fill(false);
	}

	// A test that has given no place for the copies writes none.
	private sealed class Nowhere : IAutoDisk
	{
		public Dictionary<string, byte[]> All(string end) => new Dictionary<string, byte[]>();

		public void Write(string name, byte[] data) => throw new IOException("a test keeps nothing");

		public void Delete(string name) { }
	}

	internal override string Cue => "Search by name, maker, file or key";

	// ---- reading

	internal override void Enter() => Start();

	internal override void Leave()
	{
		_stop?.Cancel();
		_stop = null;
	}

	internal override void End()
	{
		Leave();
		_list.End();
		_signs.Clear();
		_says.Clear();
		_files.Clear();
		foreach (Part p in _parts)
		{
			p.Items = new List<AutoItem>();
		}
	}

	// What starts by itself does not change from one moment to the next: it is read when the page opens and with F5.
	internal override void Tick() { }

	internal override void Fresh()
	{
		_held.Clear();
		Start();
	}

	internal int QaFirst { get; private set; }   // ms until the first place was in the list

	internal int QaQuick { get; private set; }   // and all the quick ones

	internal int QaAll { get; private set; }      // ms until everything was read

	internal int QaSigned { get; private set; }   // ms until every file had been looked at

	internal string QaTimes { get; private set; } = "";

	private sealed class Work
	{
		// Files that are not in the folder of Windows; the ones that are; and of those the ones that say they are Microsoft's. In this order:
		// what the list shows is known in a moment, and the hundreds of Windows, which it hides, take their time afterwards.
		internal readonly Queue<string> Others = new Queue<string>(), Inside = new Queue<string>(), Said = new Queue<string>();

		internal readonly HashSet<string> Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		internal int Places = AutoPlace.All.Length;

		internal long Told;

		internal readonly SemaphoreSlim Some = new SemaphoreSlim(0);
	}

	private void Start()
	{
		Leave();
		CancellationTokenSource stop = _stop = new CancellationTokenSource();
		CancellationToken over = stop.Token;
		long t0 = Stopwatch.GetTimestamp();
		int Ms() => (int)Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
		_checking = true;
		foreach (Part p in _parts)
		{
			(p.Came, p.Then) = (p.Asked, null);
		}
		Work work = new Work();
		ConcurrentDictionary<string, int> times = new ConcurrentDictionary<string, int>();
		List<AutoKept> kept = new List<AutoKept>();
		AutoBook.State? last = null;
		Dictionary<string, AutoCost> costs = new Dictionary<string, AutoCost>();

		(Part, int, List<AutoItem>, List<string>, string?) Read(Part p)
		{
			long t = Stopwatch.GetTimestamp();
			int turn = Volatile.Read(ref p.Asked);
			AutoLook l = new AutoLook(_host, p.Place.Where, over);
			string? wrong = null;
			try
			{
				p.Place.Read(l);
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch (Exception ex)   // (one place that fails takes nothing away from the others)
			{
				wrong = ex.Message.TrimEnd('.', ' ', '\r', '\n');
				Logger.Log("What starts: " + p.Place.Name + ": " + ex.Message);
			}
			List<AutoItem> all = _book.Merge(p.Place.Where, l.Found, kept, last, wrong == null && l.Unread.Count == 0);
			foreach (AutoItem i in all)
			{
				if (i.File.Length > 0)
				{
					_files[i.File] = _host.File(i.File);
					i.Cost = i.On && i.Where is AutoWhere.SignIn or AutoWhere.Tasks or AutoWhere.Services && costs.TryGetValue(i.File, out AutoCost c) ? c : null;   // (elsewhere it is not this entry that starts it)
				}
			}
			times[p.Place.Where.ToString()] = (int)Stopwatch.GetElapsedTime(t).TotalMilliseconds;
			lock (work)
			{
				foreach (AutoItem i in all)
				{
					if (i.File.Length > 0 && work.Seen.Add(i.File))
					{
						(AutoFiles.InWindows(i.File) ? work.Inside : work.Others).Enqueue(i.File);
						work.Some.Release();
					}
				}
			}
			return (p, turn, all, l.Unread, wrong);
		}

		void Show(List<(Part P, int Turn, List<AutoItem> Items, List<string> Unread, string? Wrong)> came, Action? then = null) => Dispatcher.BeginInvoke(DispatcherPriority.Normal, (Action)delegate
		{
			if (over.IsCancellationRequested || W.Over)
			{
				return;
			}
			foreach ((Part p, int turn, List<AutoItem> items, List<string> unread, string? wrong) in came)
			{
				if (p.Asked == turn)
				{
					(p.Items, p.Unread, p.Wrong, p.Read) = (items, unread, wrong, true);
				}
			}
			_last = last;
			_broken = _book.Broken;
			then?.Invoke();
			Fill(_list.IsLoaded);
			Shown();
		});

		void Done()
		{
			if (Interlocked.Decrement(ref work.Places) == 0)
			{
				Show(new List<(Part, int, List<AutoItem>, List<string>, string?)>(), delegate { QaAll = Ms(); });
				work.Some.Release(Signers);
			}
		}

		void Quiet(Action act)
		{
			try { act(); }
			catch (OperationCanceledException) { }
			catch (Exception ex) { Logger.Log("What starts: " + ex.Message); }
		}

		// Threads of its own, which end with the reading: what waits for Windows here holds up nobody else, and nothing of it stays.
		void Hand(string name, ThreadPriority how, Action act) => new Thread(() => Quiet(act)) { IsBackground = true, Priority = how, Name = name }.Start();

		// Two hands for the slow places, and two that look at the files as soon as there are some; the first do not wait for the last.
		Hand("Auto.Places", ThreadPriority.Normal, delegate
		{
			kept = _book.All();
			last = _book.Last();
			costs = _host.Costs();
			// (the top of the list is on the screen: it does not wait for what is further down)
			Part[] quick = _parts.Where(p => !p.Place.Slow).ToArray();
			Show(new List<(Part, int, List<AutoItem>, List<string>, string?)> { Read(quick[0]) }, delegate { QaFirst = Ms(); });
			Show(quick.Skip(1).Select(Read).ToList(), delegate { QaQuick = Ms(); });
			for (int i = 0; i < quick.Length; i++)
			{
				Done();
			}
			Queue<Part> slow = new Queue<Part>(_parts.Where(p => p.Place.Slow));
			for (int hand = 0; hand < 2; hand++)
			{
				Hand("Auto.Slow", ThreadPriority.Normal, delegate
				{
					while (true)
					{
						Part p;
						lock (slow)
						{
							if (slow.Count == 0)
							{
								return;
							}
							p = slow.Dequeue();
						}
						Show(new List<(Part, int, List<AutoItem>, List<string>, string?)> { Read(p) });
						Done();
					}
				});
			}
		});
		int hands = Signers;
		for (int n = 0; n < Signers; n++)
		{
			Hand("Auto.Signatures", ThreadPriority.BelowNormal, delegate
			{
				try
				{
					Look(work, over);
				}
				finally
				{
					if (Interlocked.Decrement(ref hands) == 0)
					{
						Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
						{
							if (over.IsCancellationRequested || W.Over)
							{
								return;
							}
							QaSigned = Ms();
							QaTimes = string.Join(", ", times.OrderByDescending(p => p.Value).Select(p => p.Key + " " + p.Value));
							_checking = false;
							Fill(_list.IsLoaded);
							Shown();
							Logger.Log($"What starts: the first after {QaFirst} ms, all after {QaAll} ms, {work.Seen.Count} files looked at after {QaSigned} ms ({QaTimes})");
						});
					}
				}
			});
		}
	}

	private const int Signers = 2;

	// Whose each file is. The list is told a few times a second, not after each.
	private void Look(Work work, CancellationToken over)
	{
		while (true)
		{
			work.Some.Wait(over);
			string? file;
			bool ask;
			lock (work)
			{
				ask = !work.Others.TryDequeue(out file) && work.Inside.TryDequeue(out file);
				if (file == null && !work.Said.TryDequeue(out file))
				{
					return;   // (all places are read, and nothing is left)
				}
			}
			if (ask && _host.File(file).There)
			{
				AutoSays says = _says[file] = _host.Says(file);
				if (says.Company.Contains("Microsoft", StringComparison.OrdinalIgnoreCase))
				{
					lock (work)
					{
						work.Said.Enqueue(file);
					}
					work.Some.Release();
					continue;
				}
			}
			Learn(file);
			long now = Environment.TickCount64, told = Interlocked.Read(ref work.Told);
			if (now - told > 150L && Interlocked.CompareExchange(ref work.Told, now, told) == told)
			{
				Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
				{
					if (!over.IsCancellationRequested && !W.Over)
					{
						Fill(_list.IsLoaded);
						Shown();
					}
				});
			}
		}
	}

	private void Learn(string file)
	{
		AutoFile now = _files[file] = _host.File(file);
		bool had = _signs.TryGetValue(file, out (AutoFile Of, AutoSign Sign) known);
		if (had && known.Of == now)
		{
			return;
		}
		AutoSign s = AutoSign.Of(_host, file);
		if (s.State == AutoState.Gone)
		{
			_says.TryRemove(file, out _);
		}
		else if (had || !_says.ContainsKey(file))
		{
			_says[file] = _host.Says(file);
		}
		_signs[file] = (now, s);
	}

	// What is known of the file that lies there now.
	private bool Known(string file, out AutoSign s)
	{
		bool had = _signs.TryGetValue(file, out (AutoFile Of, AutoSign Sign) known) && known.Of == _files.GetValueOrDefault(file);
		s = had ? known.Sign : AutoSign.Later;
		return had;
	}

	private readonly Dictionary<string, List<Action>> _asked = new Dictionary<string, List<Action>>(StringComparer.OrdinalIgnoreCase);   // and what waits for the answer

	// The one somebody looks at does not wait for its turn.
	private void Now(AutoItem i, Action? then = null)
	{
		bool asked = _asked.TryGetValue(i.File, out List<Action>? wait);
		wait ??= _asked[i.File] = new List<Action>();
		if (then != null)
		{
			wait.Add(then);
		}
		if (asked)
		{
			return;
		}
		Task.Run(delegate
		{
			try { Learn(i.File); }
			catch (Exception ex) { Logger.Log("What starts: " + i.File + ": " + ex.Message); }
			Dispatcher.BeginInvoke((Action)delegate
			{
				_asked.Remove(i.File);
				if (W.Over)
				{
					return;
				}
				if (Known(i.File, out _))
				{
					Fill(_list.IsLoaded);
					Shown();
					wait.ForEach(act => act());
				}
				else if (wait.Count > 0)
				{
					W.Say("Who made " + i.Name + " could not be read, so nothing was changed. Try again in a moment.");
				}
			});
		});
	}

	// One place again, after something in it was switched.
	private void Again(AutoWhere where)
	{
		Part p = _parts.First(x => x.Place.Where == where);
		int turn = Interlocked.Increment(ref p.Asked);   // (two changes one after the other: the reading after the first can end last)
		CancellationToken over = _stop?.Token ?? CancellationToken.None;
		Task.Run(delegate
		{
			try
			{
				AutoLook l = new AutoLook(_host, where, over);
				p.Place.Read(l);
				List<AutoItem> all = _book.Merge(where, l.Found, _book.All(), _last, l.Unread.Count == 0);
				foreach (AutoItem i in all.Where(i => i.File.Length > 0))
				{
					_files[i.File] = _host.File(i.File);
					Learn(i.File);
				}
				Dictionary<string, AutoCost?> costs = p.Items.GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.First().Cost);
				all.ForEach(i => i.Cost = costs.GetValueOrDefault(i.Key));
				Dispatcher.BeginInvoke((Action)delegate
				{
					if (!W.Over && p.Asked == turn)
					{
						(p.Items, p.Unread, p.Wrong, p.Read, p.Came) = (all, l.Unread, null, true, turn);
						Fill(_list.IsLoaded);
						Shown();
						Action? then = p.Then;
						p.Then = null;
						then?.Invoke();
					}
				});
			}
			catch (OperationCanceledException)
			{
				// (everything is being read again, or the page is closed)
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				Logger.Log("What starts: " + where + " again: " + ex.Message);
				Dispatcher.BeginInvoke((Action)delegate
				{
					if (!W.Over && p.Asked == turn)
					{
						(p.Then, p.Came) = (null, turn);
						(p.Wrong, p.Read) = (ex.Message.TrimEnd('.', ' ', '\r', '\n'), true);
						Fill(_list.IsLoaded);
					}
				});
			}
		});
	}

	// ---- what is in the list

	private AutoSign SignOf(AutoItem i) => i.File.Length == 0 ? AutoSign.None : Known(i.File, out AutoSign s) ? s : AutoSign.Later;

	private AutoSays SaysOf(AutoItem i) => i.File.Length > 0 && _says.TryGetValue(i.File, out AutoSays s) ? s : new AutoSays("", "", "");

	// Whether it belongs to Windows is what its signature says. Until that is known, a file that lies in the folder of Windows is held
	// back, so that hardly a row has to come or go again when it is.
	private bool OfWindows(AutoItem i)
	{
		// (a program of Windows that opens instead of another one, or when it ends, was put there by somebody: "systray.exe" in place of an
		// antivirus program is only there so that this one never opens)
		if (i.Gone || i.Vague || i.File.Length == 0 || i.Where == AutoWhere.Instead && i.Entry is "Debugger" or "MonitorProcess")
		{
			return false;
		}
		return Known(i.File, out AutoSign s) ? s.OfWindows : _files.GetValueOrDefault(i.File).There && AutoFiles.InWindows(i.File);
	}

	private bool Wants(AutoItem i, string[] words)
	{
		if (words.Length > 0)
		{
			AutoSign s = SignOf(i);
			AutoSays says = SaysOf(i);
			foreach (string w in words)
			{
				if (!(i.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) || i.About.Contains(w, StringComparison.CurrentCultureIgnoreCase) || i.Command.Contains(w, StringComparison.OrdinalIgnoreCase) || i.File.Contains(w, StringComparison.OrdinalIgnoreCase) || i.Place.Contains(w, StringComparison.OrdinalIgnoreCase) || i.Entry.Contains(w, StringComparison.OrdinalIgnoreCase)
					|| s.Who.Contains(w, StringComparison.OrdinalIgnoreCase) || says.Company.Contains(w, StringComparison.OrdinalIgnoreCase) || says.About.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
				{
					return false;
				}
			}
		}
		if (_held.Contains(i.Key))
		{
			return true;
		}
		return _only switch
		{
			Only.Unsigned => SignOf(i).State is AutoState.Not or AutoState.Wrong,
			Only.Missing => SignOf(i).State == AutoState.Gone,
			Only.Mine => i.Mine,
			Only.News => (i.News || i.Changed || i.Gone) && (!_hide || !OfWindows(i)),
			_ => !_hide || i.Mine || !OfWindows(i)
		};
	}

	private void Filter()
	{
		_held.Clear();
		_hideChip.IsChecked = _hide;
		foreach ((Only only, ToggleButton b) in _chips)
		{
			b.IsChecked = only == _only;
		}
		Fill(_list.IsLoaded);
		Shown();
	}

	protected override void Searched()
	{
		_held.Clear();
		Fill(false);
		Shown();
	}

	private void Fill(bool glide)
	{
		string[] words = Wanted.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		bool some = words.Length > 0 || _only != Only.All;
		List<AutoRow> rows = new List<AutoRow>();
		_ofWindows = 0;
		bool costs = false, mine = false;
		foreach (Part p in _parts)
		{
			int hidden = 0;
			List<AutoItem> shown = new List<AutoItem>();
			foreach (AutoItem i in p.Items)
			{
				i.Locked ??= Held(i);
				mine |= i.Mine;
				costs |= i.Cost != null;
				if (Wants(i, words))
				{
					shown.Add(i);
				}
				else if (OfWindows(i))
				{
					hidden++;
				}
			}
			_ofWindows += hidden;
			if (some && shown.Count == 0)
			{
				continue;
			}
			string note = !p.Read ? "Reading…" : p.Wrong != null ? "Could not be read: " + p.Wrong : p.Unread.Count > 0 ? p.Unread[0] + (p.Unread.Count > 1 ? " (and " + (p.Unread.Count - 1) + " more)" : "") : shown.Count > 0 || some ? "" : hidden > 0 ? "Only what belongs to Windows" : p.Items.Count == 0 ? "Nothing" : "";
			rows.Add(new AutoRow { Place = p.Place, Count = shown.Count, Note = note, Shut = p.Shut && !some });
			if (!p.Shut || some)
			{
				shown.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase) is int c && c != 0 ? c : string.CompareOrdinal(a.Key, b.Key));
				foreach (AutoItem i in shown)
				{
					rows.Add(new AutoRow { Place = p.Place, Item = i });
				}
			}
		}
		_list.Costs = costs;
		_list.Set(rows, glide);
		_chips[Only.Mine].Visibility = mine || _only == Only.Mine ? Visibility.Visible : Visibility.Collapsed;
		_chips[Only.News].Visibility = _last != null ? Visibility.Visible : Visibility.Collapsed;
		if (_last != null)
		{
			NewsWords();
		}
		bool empty = rows.Count == 0;
		_nothing.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
		if (empty)
		{
			_nothing.Text = words.Length > 0 ? "Nothing here fits these words." : _checking ? "Still looking…" : _only switch { Only.Unsigned => "Everything here is signed.", Only.Missing => "Every file is there.", Only.Mine => "Nothing was changed here.", _ => "Nothing has come since " + AutoWords.Day(_last?.When ?? default) + "." };
		}
		W.TellFoot();
	}

	private void NewsWords() => ((TextBlock)_chips[Only.News].Content).Text = ActualWidth is > 0.0 and < 700.0 ? "New" : "New since " + AutoWords.Day(_last!.When);

	private AutoSeen See(AutoItem i)
	{
		AutoSign s = SignOf(i);
		if (i.Gone)
		{
			return new AutoSeen(i.Locked ?? "", false, "", "", "", "", null);
		}
		AutoSays says = SaysOf(i);
		string what = AutoWords.What(i, says), line;
		bool gone = s.State == AutoState.Gone;
		if (gone)
		{
			line = "The file is gone: " + i.File;
		}
		else if (i.Vague && i.Command.Length > 0 && i.Host != "svchost.exe")
		{
			line = AutoWords.Told(i);
		}
		else if (i.Where == AutoWhere.SignIn)
		{
			line = (what != i.Starts ? what + "  ·  " : "") + (i.Starts == "At every sign-in" ? i.Whom : i.Starts);
		}
		else if (i.Where == AutoWhere.Tasks)
		{
			line = i.Starts + (what.Length > 0 && what != i.Starts ? "  ·  " + what : "");
		}
		else
		{
			line = what + (what != i.Starts && i.Where is not (AutoWhere.Services or AutoWhere.Drivers or AutoWhere.Known) ? "  ·  " + i.Starts : "");
		}
		DateTime day = i.When != default ? i.When : _files.GetValueOrDefault(i.File).Written;
		string state = s.State switch { AutoState.Not => "Not signed", AutoState.Wrong => s.Says, _ => "" };
		// (a program of Windows that runs something else: who made the something else, nobody knows)
		string who = i.Vague ? i.Host.Length > 0 && i.Host != "svchost.exe" ? "Through " + i.Host : "" : s.State == AutoState.Signed ? s.Who : says.Company;
		return new AutoSeen(line, gone, who, i.Vague ? "" : state, AutoWords.Day(day), i.Cost is AutoCost c ? AutoWords.Seconds(c.Seconds) : "", gone || i.File.Length == 0 ? null : W.IconOf(i.File));
	}

	internal override void IconsCame()
	{
		_list.Refresh();
		if (_open && _list.Selected is AutoItem i)
		{
			_pane.Icon(i.File.Length > 0 ? W.IconOf(i.File) : null);
		}
	}

	internal override string Foot
	{
		get
		{
			IEnumerable<AutoItem> all = _parts.SelectMany(p => p.Items).Where(i => !i.Gone);
			int on = all.Count(i => i.On && !OfWindows(i)), mine = all.Count(i => i.Mine);
			return (_checking ? "Looking who made what…  ·  " : "") + (_host.Other is string who ? "The settings of " + who + "  ·  " : "") + on.ToString("N0") + " start by themselves" + (mine > 0 ? "  ·  " + mine + " changed here" : "") + (_hide && _only == Only.All && _ofWindows > 0 ? "  ·  " + _ofWindows.ToString("N0") + " that belong to Windows are hidden" : "") + (_broken > 0 ? "  ·  " + RegText.Many(_broken, "kept copy", "kept copies") + " could not be read" : "") + (_only == Only.News && _last is AutoBook.State last && !_book.Compares(AutoWhere.Tasks, last) ? "  ·  Tasks and WMI cannot be compared with that state" : "");
		}
	}

	private void Fold(AutoPlace place)
	{
		Part p = _parts.First(x => x.Place == place);
		p.Shut = !p.Shut;
		KeepShut();
		Fill(_list.IsLoaded);
	}

	private void KeepShut() => ActivityWindow.Keep("auto.shut", _parts.Any(p => p.Shut) ? string.Join(",", _parts.Where(p => p.Shut).Select(p => p.Place.Where)) : null);

	// ---- the details

	private bool _due;

	private void Chosen()
	{
		if (_list.Selected != null && !_open && !_closed && !Tight)
		{
			Details(true);
			return;
		}
		Shown();
	}

	private bool _closed;   // he has closed them: they stay closed until he opens them again

	private void Details(bool open)
	{
		if (_list.Selected == null)
		{
			open = false;
		}
		else
		{
			_closed = !open;
		}
		if (open != _open)
		{
			_open = open;
			Lay();
			if (open)
			{
				_pane.Open();
			}
		}
		Shown();
	}

	// While somebody runs through the list with a key held down, only what he stops at is laid out.
	private void Shown()
	{
		if (_due)
		{
			return;
		}
		_due = true;
		Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
		{
			_due = false;
			if (W.Over || !_open)
			{
				return;
			}
			if (_list.Selected is not AutoItem i)
			{
				_open = false;
				Lay();
				return;
			}
			AutoSign s = SignOf(i);
			if (i.File.Length > 0 && !Known(i.File, out _))
			{
				Now(i);
			}
			_pane.Show(i, s, SaysOf(i), _files.GetValueOrDefault(i.File), AutoWords.Facts(i, s), Acts(i), i.File.Length > 0 ? W.IconOf(i.File) : null);
		});
	}

	// So small that the details take the place of the list: then they come only when they are asked for.
	private bool Tight => ActualWidth is > 0.0 and < 740.0 && ActualHeight < 460.0;

	// Beside the list, or below it when there is no room for both.
	private void Lay()
	{
		double w = ActualWidth, h = ActualHeight - 44.0;
		((TextBlock)_hideChip.Content).Text = w is > 0.0 and < 700.0 ? "Hide Windows' own" : "Hide what belongs to Windows";
		if (_last != null)
		{
			NewsWords();
		}
		_pane.Visibility = _open ? Visibility.Visible : Visibility.Collapsed;
		_list.Visibility = _open && Tight ? Visibility.Hidden : Visibility.Visible;
		bool below = _pane.Below = w < 740.0;
		if (!_open)
		{
			_list.Margin = Edge;
			return;
		}
		if (Tight)
		{
			_list.Margin = Edge;
			(_pane.Width, _pane.Height, _pane.HorizontalAlignment, _pane.VerticalAlignment, _pane.Margin) = (double.NaN, double.NaN, HorizontalAlignment.Stretch, VerticalAlignment.Stretch, new Thickness(4.0, 0.0, 4.0, 0.0));
			return;
		}
		if (below)
		{
			double high = Math.Clamp(Math.Round(h * 0.5), 150.0, 260.0);
			_list.Margin = new Thickness(Edge.Left, 0.0, Edge.Right, high + 8.0);
			(_pane.Width, _pane.Height, _pane.HorizontalAlignment, _pane.VerticalAlignment, _pane.Margin) = (double.NaN, high, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, new Thickness(4.0, 0.0, 4.0, 0.0));
			return;
		}
		double wide = Math.Clamp(Math.Round(w * 0.36), 300.0, 380.0);
		_list.Margin = new Thickness(Edge.Left, 0.0, wide + 8.0, 0.0);
		(_pane.Width, _pane.Height, _pane.HorizontalAlignment, _pane.VerticalAlignment, _pane.Margin) = (wide, double.NaN, HorizontalAlignment.Right, VerticalAlignment.Stretch, new Thickness(0.0, 0.0, 4.0, 0.0));
	}

	private List<AutoPane.Act> Acts(AutoItem i)
	{
		List<AutoPane.Act> all = new List<AutoPane.Act>();
		if (i.Mine && !i.Gone)
		{
			all.Add(new AutoPane.Act(0xE7A7, "Put back", "As it was before it was changed here", () => PutBack(i)));
		}
		if (i.Tag is ServiceTable.Service s && i.On && i.Locked == null && i.Where == AutoWhere.Services)
		{
			all.Add(new AutoPane.Act(0xE7C4, "Only on request", "It no longer starts with this PC, but programs that need it can still start it", () => ByHand(i, s)));
		}
		if (i.File.Length > 0 && !i.Gone)
		{
			bool there = _files.GetValueOrDefault(i.File).There;
			all.Add(new AutoPane.Act(0xE838, "Open folder", "Shows the file where it lies (Ctrl+O)", () => Folder(i), there));
			all.Add(new AutoPane.Act(0xE90F, "Properties", "Windows' own page about the file (Alt+Enter)", () => FileShell.Properties(i.File), there));
		}
		if (PlaceName(i) is string where)
		{
			all.Add(new AutoPane.Act(0xE8A7, where, "Opens the place it is written in (Ctrl+R)", () => OpenPlace(i)));
		}
		all.Add(new AutoPane.Act(0xE774, "Search the web", "Looks for its name and file", () => ActivityWindow.SearchOnline(Sought(i))));
		if (i.Erasable && !i.On && !i.Gone)
		{
			all.Add(new AutoPane.Act(0xE74D, "Delete for good…", "Takes its entry away, after a question (Delete)", () => Erase(i)));
		}
		return all;
	}

	private static string Sought(AutoItem i) => i.Name + (Path.GetFileName(i.File.AsSpan()) is { Length: > 0 } f && !f.ToString().Equals(i.Name, StringComparison.OrdinalIgnoreCase) ? " " + f.ToString() : "");

	private static string? PlaceName(AutoItem i) => i.Gone ? null : i.Where switch { AutoWhere.Tasks => "Scheduled tasks", AutoWhere.Services => "Services", _ when i.Place.StartsWith("HKEY_", StringComparison.Ordinal) => "Registry editor", AutoWhere.SignIn when i.Place.Contains('\\') => "Startup folder", _ => null };

	private static void OpenPlace(AutoItem i)
	{
		if (ToolRun.Testing)
		{
			return;
		}
		switch (i.Where)
		{
			case AutoWhere.Tasks: TskWindow.Open(i.Place); break;
			case AutoWhere.Services: SvcWindow.Open(((ServiceTable.Service)i.Tag!).Name); break;
			default:
				if (i.Place.StartsWith("HKEY_", StringComparison.Ordinal))
				{
					RegWindow.Open(AutoPerson.Now?.Key(i.Place) ?? i.Place);
				}
				else if (i.Place.Contains('\\'))
				{
					ShellLaunch.Run(delegate { FileShell.RevealInExplorer(Path.Combine(i.Place, i.Entry)); });
				}
				break;
		}
	}

	private static void Folder(AutoItem i)
	{
		if (!ToolRun.Testing)
		{
			ShellLaunch.Run(delegate { FileShell.RevealInExplorer(i.File); });
		}
	}

	internal static void Copy(string text) => CopyText(text);

	// ---- switching

	// Why it is left alone, with what is known of its file by now.
	private string? Held(AutoItem i) => i.IfWindows == null || i.Kept is { Out: true } ? null : AutoWords.Held(i, SignOf(i), SaysOf(i));

	// The row as it is now: everything can have been read again while a question stood there or a file was looked at.
	private AutoItem Row(AutoItem i) => _parts.First(p => p.Place.Where == i.Where).Items.Find(x => x.Key == i.Key) ?? i;

	// sure: the question has been answered. What keeps it from being switched is asked all the same.
	private void Turn(AutoItem i, bool on, bool sure = false)
	{
		i = Row(i);
		if (i.Gone || i.On == on || _busy.Contains(i.Key))
		{
			return;
		}
		if ((i.Locked ?? Held(i)) is string why)
		{
			W.Say(why);
			return;
		}
		if (i.IfWindows != null && i.File.Length > 0 && !Known(i.File, out _))
		{
			W.Say("Looking who made " + i.Name + "…");
			Now(i, () => Turn(i, on, sure));
			return;
		}
		bool windows = OfWindows(i);
		if (!on && !sure && i.Kept == null && !i.Before && (i.Ask != null || windows))
		{
			W.Confirm((windows ? i.Name + " belongs to Windows. " : "Switch off " + i.Name + "? ") + (i.Ask ?? "Something you use may need it.") + (i.Ask == SvcCare.Keyboard() ? " Once you are signed in, you can put it back here." : " You can put it back here at any time."), "Switch off", () => Turn(i, false, true));
			return;
		}
		Set(i, on, false);
	}

	private void Set(AutoItem i, bool on, bool anyway) => Carry(i, on, was => _book.Set(was, on, anyway), () => Set(i, on, true));

	private void Carry(AutoItem i, bool on, Func<AutoItem, AutoBook.Answer> act, Action? anyway = null)
	{
		bool was = i.On;
		AutoItem before = i.As(was);   // (what is done goes by how it was, while the row shows how it will be)
		i.On = on;          // (the switch moves at once, and comes back when Windows refuses)
		_busy.Add(i.Key);
		_held.Add(i.Key);
		_list.Refresh();
		Task.Run(delegate
		{
			AutoBook.Answer a;
			try
			{
				a = act(before);
			}
			catch (Exception ex)
			{
				Logger.Log("What starts: " + i.Name + ": " + ex.Message);
				a = new AutoBook.Answer(ex.Message.TrimEnd('.'));
			}
			Dispatcher.BeginInvoke((Action)delegate
			{
				_busy.Remove(i.Key);
				if (W.Over)
				{
					return;
				}
				i.On = a.Wrong == null && a.Conflict == null ? on : was;
				_list.Refresh();
				if (a.Wrong != null || a.Conflict != null)
				{
					_parts.First(p => p.Place.Where == i.Where).Then = null;   // (it is not read again, so nothing waits for that)
				}
				if (a.Conflict != null && anyway != null)
				{
					W.Confirm(a.Conflict, "Put it there", anyway);
					return;
				}
				if (a.Wrong != null)
				{
					if (!Refused(a.Wrong))
					{
						W.Say(i.Name + ": " + a.Wrong + ".");
					}
					Shown();
					return;
				}
				if (on != was)
				{
					_done.Push((i.Key, was));
				}
				W.Say(a.Note ?? (on != was ? Said(i, on) : i.Name + " is as it was before it was changed here."));
				Again(i.Where);
			});
		});
	}

	private static string Said(AutoItem i, bool on) => i.Name + (i.Tag is ServiceTable.Service { Template.Length: > 0 }
		? on ? " starts again with the next sign-in." : " does not start any more with the next sign-in. What runs of it now goes on until then."
		: on
		? i.How == AutoHow.Service ? " starts with this PC again." : " starts by itself again."
		: i.Where is AutoWhere.Services or AutoWhere.Drivers ? " does not start any more. What runs of it now ends with the next start of this PC." : i.Where == AutoWhere.Explorer ? " is off. Explorer forgets it with the next sign-in." : " does not start by itself any more.");

	private void PutBack(AutoItem i)
	{
		if (_busy.Contains(i.Key))
		{
			return;
		}
		if (i.Tag is ServiceTable.Service s && i.Kept == null)
		{
			Carry(i, i.WasOn, _ => _host.Started().TryGetValue(s.Book, out ServiceTable.Starts was) ? new AutoBook.Answer(_host.Start(s, was)) : new AutoBook.Answer("how it started before is not known any more"));
			return;
		}
		if (i.Kept == null)
		{
			Set(i, !i.On, false);
			return;
		}
		// (not simply the other way: somebody else can have switched it since, and then it may be as it was already)
		void Back(bool anyway) => Carry(i, i.WasOn, was => _book.Back(was, anyway), () => Back(true));
		Back(false);
	}

	private void ByHand(AutoItem i, ServiceTable.Service s)
	{
		void Now() => Carry(i, false, _ => new AutoBook.Answer(_host.Start(s, ServiceTable.Starts.ByHand), null, i.Name + " starts only when something asks for it."));
		if (i.Ask != null || OfWindows(i))
		{
			W.Confirm(i.Name + " no longer starts with this PC then. " + (i.Ask ?? "It belongs to Windows, and something you use may wait for it.") + " You can put it back here at any time.", "On request", Now);
			return;
		}
		Now();
	}

	// Where Windows asks before it gives administrator rights, the launcher does not have them: the window can be opened with them.
	private bool Refused(string wrong)
	{
		if (!AutoBook.NeedsRights(wrong) || !ToolRun.CanRise)
		{
			return false;
		}
		W.Confirm("Windows lets only administrators change this. Open the window again as administrator?", "As administrator", Rise);
		return true;
	}

	private void Rise()
	{
		if (ToolRun.Rise(ToolRun.Auto))
		{
			W.Close();
		}
	}

	private void Erase(AutoItem i)
	{
		Part of = _parts.First(p => p.Place.Where == i.Where);
		if (_busy.Contains(i.Key) || of.Came != of.Asked)
		{
			of.Then = delegate
			{
				if (of.Items.FirstOrDefault(x => x.Key == i.Key) is AutoItem now)
				{
					Erase(now);   // (just switched off: whether it can go is known when the place is read again)
				}
			};
			return;
		}
		if (i.On || !i.Erasable || i.Gone)
		{
			W.Say(i.On && i.Erasable ? "Switch it off first. Once it is off, it can be deleted." : "It is not deleted here. The program it came with takes it away.");
			return;
		}
		string after = i.How switch { AutoHow.Task => "The window Scheduled tasks keeps a copy and can put it back.", AutoHow.Flag when !i.Place.StartsWith("HKEY_", StringComparison.Ordinal) => "It goes to the Recycle Bin.", AutoHow.Flag => "The registry editor keeps the change and can undo it.", _ => "The copy kept here is the only one: this cannot be undone." };
		W.Confirm("Delete the entry of " + i.Name + "? The program itself stays. " + after, "Delete", delegate
		{
			Task.Run(delegate
			{
				string? wrong;
				try { wrong = _book.Erase(i); }
				catch (Exception ex) { wrong = ex.Message.TrimEnd('.'); }
				Dispatcher.BeginInvoke((Action)delegate
				{
					if (W.Over)
					{
						return;
					}
					if (wrong != null)
					{
						if (!Refused(wrong))
						{
							W.Say(i.Name + ": " + wrong + ".");
						}
						return;
					}
					_held.Remove(i.Key);
					W.Say("The entry of " + i.Name + " is deleted.");
					Again(i.Where);
				});
			});
		});
	}

	// ---- menus and keys

	private ContextMenu? Menu()
	{
		if (_list.Selected is not AutoItem i)
		{
			return null;
		}
		ContextMenu m = MenuOf();
		if (i.Locked == null && i.How != AutoHow.None)
		{
			m.Items.Add(TaskbarContextMenu.Leaf(i.On ? "Switch off" : "Switch on", delegate { Turn(i, !i.On); }));
		}
		if (!_open)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Details", 0xE946, delegate { Details(true); }));
		}
		foreach (AutoPane.Act a in Acts(i))
		{
			AutoPane.Act act = a;
			m.Items.Add(TaskbarContextMenu.Leaf(act.Name, act.Glyph, delegate { act.Do(); }));
			((MenuItem)m.Items[^1]!).IsEnabled = act.On;
		}
		m.Items.Add(TaskbarContextMenu.Sep());
		m.Items.Add(TaskbarContextMenu.Leaf("Copy the line", delegate { CopyLine(i); }));
		if (i.Command.Length > 0)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Copy the command", delegate { CopyText(i.Command); }));
		}
		return m;
	}

	private void CopyLine(AutoItem i) => CopyText(string.Join("\t", AutoWords.Row(i, SignOf(i), SaysOf(i))));

	private void More(Button at)
	{
		ContextMenu m = MenuOf();
		m.PlacementTarget = at;
		m.Placement = PlacementMode.Bottom;
		m.Items.Add(TaskbarContextMenu.Leaf("Read everything again  (F5)", 0xE72C, Fresh));
		m.Items.Add(TaskbarContextMenu.Sep());
		m.Items.Add(TaskbarContextMenu.Leaf(_last == null ? "Remember how it is now, to compare later" : "Remember how it is now, in place of " + _last.When.ToString("d MMMM", CultureInfo.InvariantCulture), 0xE74E, Remember));
		m.Items.Add(TaskbarContextMenu.Leaf("Save the list as a table (CSV)…  (Ctrl+S)", 0xE78C, () => Export(true)));
		m.Items.Add(TaskbarContextMenu.Leaf("Save the list as text…", () => Export(false)));
		m.Items.Add(TaskbarContextMenu.Sep());
		bool any = _parts.Any(p => !p.Shut);
		m.Items.Add(TaskbarContextMenu.Leaf(any ? "Close all places" : "Open all places", delegate
		{
			foreach (Part p in _parts)
			{
				p.Shut = any;
			}
			KeepShut();
			Fill(_list.IsLoaded);
		}));
		if (ToolRun.CanRise)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Open as administrator", 0xE7EF, Rise));
		}
		m.IsOpen = true;
	}

	private void Remember()
	{
		if (_parts.Any(p => !p.Read))
		{
			W.Say("It is still being read. Try again in a moment.");
			return;
		}
		List<AutoItem> all = _parts.SelectMany(p => p.Items).ToList();
		List<AutoWhere> unread = _parts.Where(p => p.Wrong != null || p.Unread.Count > 0).Select(p => p.Place.Where).ToList();
		Task.Run(delegate
		{
			string said;
			try
			{
				_last = _book.Save(all, unread);
				said = "Remembered. \"New since " + AutoWords.Day(_last.When) + "\" shows what has come or changed since.";
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				said = "It could not be remembered: " + ex.Message;
			}
			Dispatcher.BeginInvoke((Action)delegate
			{
				if (!W.Over)
				{
					W.Say(said);
					Start();
				}
			});
		});
	}

	private List<AutoItem> Listed_() => _list.QaRows.Where(r => r.Item != null).Select(r => r.Item!).ToList();

	// What the list shows now, with its filters: whoever wants all of it takes them away first.
	internal string Table(bool csv) => AutoWords.Table(Listed_().Select(i => AutoWords.Row(i, SignOf(i), SaysOf(i))), csv);

	private void Export(bool csv)
	{
		if (ToolRun.Testing)
		{
			return;
		}
		Microsoft.Win32.SaveFileDialog f = new Microsoft.Win32.SaveFileDialog { FileName = $"What starts by itself {DateTime.Now:yyyy-MM-dd HH.mm}." + (csv ? "csv" : "txt"), Filter = csv ? "Table (*.csv)|*.csv" : "Text (*.txt)|*.txt", AddExtension = true };
		if (f.ShowDialog(W) != true)
		{
			return;
		}
		string file = f.FileName, text = Table(csv);
		int lines = Listed_().Count;
		Task.Run(delegate
		{
			string said;
			try
			{
				File.WriteAllText(file + ".part", text, new UTF8Encoding(true));
				File.Move(file + ".part", file, overwrite: true);
				said = RegText.Many(lines, "line", "lines") + " saved as " + Path.GetFileName(file) + ".";
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				said = "It could not be saved: " + ex.Message;
			}
			W.Dispatcher.BeginInvoke((Action)delegate { W.Say(said); });
		});
	}

	internal override bool OnKey(KeyEventArgs e)
	{
		ModifierKeys with = Keyboard.Modifiers;
		AutoItem? i = _list.Selected;
		if (W.Typing)
		{
			if (e.Key is Key.Down or Key.Enter)
			{
				_list.Focus();
				return true;
			}
			return false;
		}
		if (with == ModifierKeys.Control)
		{
			switch (e.Key)
			{
				case Key.H:
					_hide = !_hide;
					ActivityWindow.Keep("auto.all", _hide ? null : "1");
					Filter();
					return true;
				case Key.U or Key.M:
					Only which = e.Key == Key.U ? Only.Unsigned : Only.Missing;
					_only = _only == which ? Only.All : which;
					Filter();
					return true;
				case Key.S:
					Export(true);
					return true;
				case Key.Z when _done.Count > 0:
					(string key, bool on) = _done.Pop();
					if (_parts.SelectMany(p => p.Items).FirstOrDefault(x => x.Key == key) is AutoItem back && back.On != on)
					{
						Set(back, on, false);
						_list.Select(key, true);
					}
					return true;
				case Key.C when i != null && Keyboard.FocusedElement is not TextBox { SelectionLength: > 0 }:
					CopyLine(i);
					W.Say("Copied.");
					return true;
				case Key.O when i is { File.Length: > 0 }:
					Folder(i);
					return true;
				case Key.R when i != null && PlaceName(i) != null:
					OpenPlace(i);
					return true;
			}
		}
		if (i != null && _list.HasKeys)
		{
			if (e.Key == Key.Delete && with == ModifierKeys.None)
			{
				Erase(i);
				return true;
			}
			if (e.Key == Key.System && e.SystemKey == Key.Enter && i.File.Length > 0 && !ToolRun.Testing)
			{
				FileShell.Properties(i.File);
				return true;
			}
		}
		return false;
	}

	// ---- tests

	internal AutoList QaList => _list;

	internal AutoPane QaPane => _pane;

	internal bool QaChecking => _checking;

	internal bool QaRead => _parts.All(p => p.Read);

	internal IEnumerable<AutoItem> QaItems => _parts.SelectMany(p => p.Items);

	internal AutoItem? QaItem(string name, AutoWhere? where = null) => QaItems.FirstOrDefault(i => i.Name == name && (where == null || i.Where == where));

	internal AutoSign QaSign(AutoItem i) => SignOf(i);

	internal bool QaOfWindows(AutoItem i) => OfWindows(i);

	internal void QaTurn(AutoItem i, bool on) => Turn(i, on);

	internal void QaPutBack(AutoItem i) => PutBack(i);

	internal void QaErase(AutoItem i) => Erase(i);

	internal void QaDetails(bool open) => Details(open);

	internal void QaRemember() => Remember();

	internal bool QaBusy => _busy.Count > 0;

	internal int QaFiles => _signs.Count;

	internal string QaOnly(string which, bool on)
	{
		if (which == "hide")
		{
			_hide = on;
		}
		else
		{
			_only = on ? Enum.Parse<Only>(which) : Only.All;
		}
		Filter();
		return string.Join(", ", Listed_().Select(i => i.Name));
	}

	internal string QaNote(AutoWhere w) => _list.QaRows.FirstOrDefault(r => r.Item == null && r.Place.Where == w)?.Note ?? "";
}
