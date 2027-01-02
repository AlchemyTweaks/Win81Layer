#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Win81Layer;

// Another program asks for a file: our own window for choosing (FilesWindow.Pick.cs) in the place of Windows' dialog.
// The real dialog stays and does the work. It is only not seen, and is told from outside what was chosen, as if somebody had typed it;
// so the program gets what it always gets. Nothing is loaded into the other program and no class of Windows is replaced.
// When: Windows makes the dialog the window in front while it is still being built, about 200 ms before its first picture (open, folder)
// or about 40 ms (save). That is the one moment it is looked at. One that is seen already, has parts nobody here knows, or belongs to a
// program with more rights is left alone.
// Whatever goes wrong ends in the same way: the real dialog is seen again and works as always. (PickerMark: also when this process is gone.)
internal static class Picker
{
	internal const int ShowMs = 400;      // from when the real one would be seen until ours is: later than that, the real one is seen

	internal const int HangMs = 3000;     // the shell does not answer for so long while ours is open: the same

	private const int ReadyMs = 6000, TakesMs = 1500, Short = 400;

	private const int OddMs = 50;         // a part nobody knows counts when it stays: while a dialog is built, parts are seen that go again

	private const int CalmMs = 35;        // the real one comes to itself after its first moment, before ours takes the front from it

	private static readonly object Gate = new object();

	private static readonly Dictionary<nint, Session> Open = new Dictionary<nint, Session>();

	private static readonly SortedSet<string> Asked_ = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

	private static volatile bool _on;

	private static volatile HashSet<string> _not = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private static bool _begun, _stopped, _rehearsed;

	private static Ear? _ear;

	private static readonly HookProc Heard = Front;   // (kept for good: Windows may still call it a moment after the last word)

	// ----- on and off

	internal static bool Wanted(AppSettings s) => s.OwnPicker && FileBrowser.Wanted(s) && !SystemParameters.HighContrast && !ShellProfileManager.StandsBack(s);

	// At the start: what an earlier shell left unseen is seen again, and then as it is set. UI thread.
	internal static void Begin()
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		PickerMark.PutBackSoon();
		if (!_begun)
		{
			_begun = true;
			SystemParameters.StaticPropertyChanged += delegate(object? _, System.ComponentModel.PropertyChangedEventArgs e)
			{
				if (e.PropertyName == nameof(SystemParameters.HighContrast))
				{
					Application.Current?.Dispatcher.BeginInvoke(Follow);
				}
			};
		}
		Follow();
	}

	// The setting changed. UI thread.
	internal static void Follow()
	{
		if (_stopped || !_begun || SettingsStore.ReadOnlyDiagnostics || Application.Current is not App { IsRunningShell: true })
		{
			return;
		}
		AppSettings s = SettingsStore.FastSnapshot;
		_not = new HashSet<string>((s.OwnPickerNot ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
		bool on = Wanted(s);
		if (on == _on)
		{
			return;
		}
		_on = on;
		if (on)
		{
			_ear = new Ear();
			new Thread(_ear.Listen) { IsBackground = true, Name = "File dialogs", Priority = ThreadPriority.AboveNormal }.Start();
			// The first time takes three times as long as any other, and the real one would be seen then: once beforehand, when the start is over.
			DispatcherTimer once = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(6.0) };
			once.Tick += delegate
			{
				once.Stop();
				if (_on && !_rehearsed)
				{
					_rehearsed = true;
					long at = Stopwatch.GetTimestamp();
					FilesWindow.RehearseChoice();
					Logger.Log($"Choosing files: made ready in {Stopwatch.GetElapsedTime(at).TotalMilliseconds:0} ms");
				}
			};
			once.Start();
		}
		else
		{
			Deaf();
			foreach (Session x in All())
			{
				x.End("switched off");
			}
		}
		Logger.Log("Choosing files of other programs: " + (on ? "in our own window" : "in Windows' dialog"));
	}

	// The shell ends: every dialog is seen again before it is gone. UI thread.
	internal static void Stop()
	{
		_stopped = true;
		_on = false;
		Deaf();
		Session[] all = All();
		foreach (Session x in all)
		{
			x.End("the shell ends");
		}
		foreach (Session x in all)
		{
			PickerMark.Seen(x.Dialog);   // (asks no other program anything)
		}
		if (all.Length > 0)
		{
			Task.Run(delegate
			{
				foreach (Session x in all)
				{
					PickerMark.Show(x.Dialog);
				}
			}).Wait(600);
		}
	}

	private static void Deaf()
	{
		_ear?.Stop();
		_ear = null;
	}

	private static Session[] All()
	{
		lock (Gate)
		{
			return Open.Values.ToArray();
		}
	}

	// The programs that have asked for a file since the shell began.
	internal static string[] Asked()
	{
		lock (Gate)
		{
			return Asked_.ToArray();
		}
	}

	// ----- a dialog comes

	// A thread that only waits: at rest it takes nothing, and it is never held up by the shell's own windows.
	private sealed class Ear
	{
		private uint _id;      // nought: not listening yet, or not any more

		private bool _over;

		internal void Listen()
		{
			PeekMessageW(out Msg _, 0, 0u, 0u, 0u);   // (from here on a word to this thread is kept)
			lock (this)
			{
				if (_over)
				{
					return;   // (switched off again before it began)
				}
				_id = GetCurrentThreadId();
			}
			nint hook = SetWinEventHook(3u, 3u, 0, Heard, 0u, 0u, 2u);   // EVENT_SYSTEM_FOREGROUND, out of context, not for our own windows
			if (hook == 0)
			{
				Logger.Log("Choosing files of other programs: Windows gives no word of its dialogs");
			}
			else
			{
				while (GetMessageW(out Msg _, 0, 0u, 0u) > 0)
				{
				}
				UnhookWinEvent(hook);
			}
			lock (this)
			{
				_id = 0u;   // (Windows gives the number to another thread one day)
			}
		}

		internal void Stop()
		{
			lock (this)
			{
				_over = true;
				if (_id != 0u)
				{
					PostThreadMessageW(_id, 0x0012u, 0, 0);   // WM_QUIT
				}
			}
		}
	}

	private static void Front(nint hook, uint what, nint h, int item, int child, uint thread, uint time)
	{
		if (item != 0 || h == 0 || !_on)
		{
			return;
		}
		try
		{
			Session? mine;
			lock (Gate)
			{
				mine = Open.GetValueOrDefault(h) ?? Open.Values.FirstOrDefault(x => x.Owner == h);
			}
			if (mine != null)
			{
				mine.Forward();
				return;
			}
			if (Slipstream.Resting || !Fresh(h) || !Wanted(SettingsStore.FastSnapshot))
			{
				return;
			}
			string program = OtherFrames.ProgramOf(h);
			Session s = new Session(h);
			lock (Gate)
			{
				if (program.Length > 0)
				{
					Asked_.Add(program);
				}
				if (program.Length == 0 || _not.Contains(program) || Open.Count >= 6 || Open.ContainsKey(h))
				{
					return;
				}
				Open[h] = s;
			}
			new Thread(s.Run) { IsBackground = true, Name = "File dialog", Priority = ThreadPriority.AboveNormal }.Start();
		}
		catch (Exception ex)
		{
			Logger.Log("Choosing files: " + Why(ex));
		}
	}

	// What went wrong, for the log: its kind and where. Never its words, they may name a file.
	internal static string Why(Exception ex) => $"{ex.GetType().Name} {ex.HResult:X8} in {ex.TargetSite?.DeclaringType?.Name}.{ex.TargetSite?.Name}";

	// Surely one of Windows' dialogs for files, and not seen yet: made from the template only those have. (A message, a dialog for
	// colours or printing has the same class.)
	internal static bool Fresh(nint h) => (GetWindowLongW(h, -16) & 0x50000000) == 0 && Is(h);

	internal static bool Is(nint h)
	{
		if (ClassOf(h) != "#32770" || ClassOf(GetDlgItem(h, 1120)) != "ListBox" || GetDlgItem(h, 1) == 0 || GetDlgItem(h, 2) == 0)
		{
			return false;
		}
		foreach (int id in new[] { 1091, 1092, 1093, 1095 })
		{
			if (ClassOf(GetDlgItem(h, id)) != "Static")
			{
				return false;
			}
		}
		return true;
	}

	// ----- its parts

	internal sealed record Parts(PickKind Kind, nint Name, nint Types, nint Ok, string Address);

	internal enum Sense
	{
		NotYet,     // still being built
		Strange,    // it has a part nobody here knows: hands off
		Clear
	}

	// What it is made of. Only looked at, no message is sent.
	internal static Sense Understand(nint h, out Parts parts)
	{
		Dictionary<nint, (string Class, bool Seen, bool Inside)> all = new Dictionary<nint, (string, bool, bool)>();
		nint open = 0, folder = 0, save = 0, types = 0, ok = 0;
		int bars = 0;
		bool strange = false, view = false;
		string address = "";
		EnumChildWindows(h, delegate(nint c, nint _)
		{
			nint above = GetAncestor(c, 1u);
			string name = ClassOf(c);
			(string Class, bool Seen, bool Inside) up = above == h ? ("", true, false) : all.GetValueOrDefault(above, ("?", true, false));
			int style = GetWindowLongW(c, -16), id = GetDlgCtrlID(c);
			bool seen = up.Seen && (style & 0x10000000) != 0;
			// (what lies in the list of files, the tree at the side and the bar above is Windows' own)
			bool whole = name is "SHELLDLL_DefView" or "NamespaceTreeControl" or "WorkerW" or "Shell Preview Extension Host";
			all[c] = (name, seen, up.Inside || whole);
			view |= name == "SHELLDLL_DefView";
			if (up.Inside)
			{
				if (id == 1001 && name == "ToolbarWindow32" && up.Class == "Breadcrumb Parent")
				{
					address = TextOf(c);
				}
				return true;
			}
			bool direct = above == h;
			switch (name)
			{
			case "Edit" when direct && id == 1152:
				folder = c;
				return true;
			case "Edit" when id == 1148 && up.Class == "ComboBox":
				open = c;
				return true;
			case "Edit" when id == 1001 && up.Class == "ComboBox":
				save = c;
				return true;
			case "Button" when direct && id == 1:
				ok = c;
				strange |= (style & 0xF) > 1;   // (one with a list of further answers)
				return true;
			case "ComboBox" when direct && id == 1136:
				types = seen ? c : types;
				return true;
			}
			if (!seen || whole)
			{
				return true;
			}
			bool known = name switch
			{
				"DUIViewWndClassName" => direct,
				"DirectUIHWND" or "CtrlNotifySink" or "ScrollBar" or "FloatNotifySink" => true,
				"Static" => direct && id is 1089 or 1090,
				"Button" => direct && id == 2,
				"ComboBoxEx32" => direct && id == 1148,
				"ComboBox" when up.Class == "ComboBoxEx32" => id == 1148,
				"ComboBox" when up.Class == "FloatNotifySink" => (style & 3) == 2 || Free(c),
				"ToolbarWindow32" => direct && ++bars == 1 && TextOf(c).Length == 0,   // ("Hide folders" when saving)
				_ => false
			};
			strange |= !known;
			return true;

			// A list of kinds when saving; a second one is a question of the program.
			bool Free(nint list)
			{
				bool first = types == 0;
				types = list;
				return first;
			}
		}, 0);
		PickKind kind = folder != 0 ? PickKind.Folder : save != 0 && open == 0 ? PickKind.Save : PickKind.Open;
		strange |= kind != PickKind.Save && (bars > 0 || all.Values.Any(x => x.Class == "FloatNotifySink" && x.Seen)) || (open != 0 ? 1 : 0) + (save != 0 ? 1 : 0) + (folder != 0 ? 1 : 0) > 1;
		nint field = folder != 0 ? folder : open != 0 ? open : save;
		parts = new Parts(kind, field, types, ok, address);
		return strange ? Sense.Strange : !view || address.Length == 0 || field == 0 || ok == 0 ? Sense.NotYet : Sense.Clear;
	}

	// ----- one dialog

	private sealed class Session
	{
		internal readonly nint Dialog, Owner;

		private readonly AutoResetEvent _wake = new AutoResetEvent(false);

		private readonly long _began = Stopwatch.GetTimestamp();

		private readonly PickWish _early = new PickWish { Known = false };

		private FilesWindow? _ours;          // (UI thread)

		private volatile PickAnswer? _answer;

		private volatile string? _ends;      // why the real one is to be seen again

		private volatile bool _gaveUp, _windows, _drawn, _shown, _over, _asks;

		private volatile bool _left;         // ours is closed, whatever it has said before: nobody can answer there any more

		private readonly uint _pid;

		private HashSet<nint>? _had;         // the windows its program had before the button was pressed

		private bool _heard;                 // it asked something

		private string _pressing = "";       // what its button looked like when it had to be pressed again

		private long _due, _hidAt, _clearAt, _readAt, _madeAt, _shownAt;   // _due: when the real one would have been seen

		private nint _handle;

		internal Session(nint h)
		{
			Dialog = h;
			Owner = GetWindow(h, 4u);
			GetWindowThreadProcessId(h, out _pid);
		}

		internal void End(string why)
		{
			_ends ??= why;
			_wake.Set();
		}

		// The program, or its dialog that is not seen, came to the front: ours goes with it.
		internal void Forward()
		{
			if (_shown && !_over && !_asks && !_left)
			{
				Ui(DispatcherPriority.Input, w =>
				{
					if (!_asks && w.IsVisible && !w.IsActive)
					{
						Take(w);
					}
				});
			}
		}

		private void Ui(DispatcherPriority when, Action<FilesWindow> what) => Application.Current?.Dispatcher.BeginInvoke(when, (Action)delegate
		{
			if (_over || _left || _ours is not { } w)
			{
				return;
			}
			try
			{
				what(w);
			}
			catch (Exception ex)
			{
				Logger.Log("Choosing files: " + Why(ex));
				End("ours has a fault");
			}
		});

		internal void Run()
		{
			string how = "";
			try
			{
				how = Work();
			}
			catch (Exception ex)
			{
				how = "given back: " + Why(ex);
			}
			finally
			{
				_over = true;
				bool left = IsWindow(Dialog);
				bool tidy = PickerMark.Seen(Dialog);
				if (left && _handle != 0)
				{
					// (from here, and before anything that may wait: the shell or the other program may be standing still, and ours lies over it)
					if (GetForegroundWindow() == _handle)
					{
						SetForegroundWindow(Dialog);
					}
					Look.Cloak(_handle, true);
				}
				Close(left);
				if (tidy)
				{
					PickerMark.Tidy(Dialog);
				}
				lock (Gate)
				{
					Open.Remove(Dialog);
				}
			}
			if (how.Length > 0)
			{
				Logger.Log($"Choosing files: {how} (ms from its first sign: unseen {At(_hidAt)}, understood {At(_clearAt)}, read {At(_readAt)}, ours made {At(_madeAt)}, ours seen {At(_shownAt)}; the real one would be seen {At(_due)})");
			}
		}

		private string At(long t) => t == 0L ? "-" : Ms(_began, t).ToString("0");

		private static double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;

		private bool Seen => (GetWindowLongW(Dialog, -16) & 0x10000000) != 0;

		// Beside the work, which may have to wait for the other program: when would the real one be seen, and is ours there in time?
		private void Watch()
		{
			long calm = Environment.TickCount64 + ReadyMs;
			while (!_over && _due == 0L && IsWindow(Dialog))   // (to the end: a program may take very long until its dialog is seen)
			{
				if (Seen)
				{
					_due = Stopwatch.GetTimestamp();
					_wake.Set();
					break;
				}
				Thread.Sleep(Environment.TickCount64 < calm ? 5 : 30);
			}
			while (!_over && !_shown && _due != 0L)
			{
				if (Ms(_due, Stopwatch.GetTimestamp()) > ShowMs)
				{
					_ends ??= "ours was not there in time";
					PickerMark.Show(Dialog);   // (at once, whatever the other thread is waiting for)
					_wake.Set();
					return;
				}
				Thread.Sleep(15);
			}
		}

		private string Work()
		{
			_early.Place = LastPlace ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			GetWindowRect(Owner != 0 && !IsIconic(Owner) ? Owner : Dialog, out Box r);
			_early.Over = new Rect(r.Left, r.Top, Math.Max(0, r.Right - r.Left), Math.Max(0, r.Bottom - r.Top));
			bool folder = GetDlgItem(Dialog, 1152) != 0;
			if (!folder)
			{
				Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Send, (Action)Ready);
			}
			new Thread(Watch) { IsBackground = true, Name = "File dialog, in time" }.Start();
			// Its program is busy building it and answers only in between: this may take a while, and is why it has a thread of its own.
			if (!PickerMark.Hide(Dialog))
			{
				return _ends != null ? "given back: " + _ends : "";   // (more rights than ours, or transparent by itself)
			}
			_hidAt = Stopwatch.GetTimestamp();
			if (folder)
			{
				Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Send, (Action)Ready);   // (one for folders has to be left alone until then)
			}
			string program = NameOf(OtherFrames.PathOf(Dialog));
			Parts p;
			long until = Environment.TickCount64 + ReadyMs, odd = 0L;
			while (true)
			{
				Sense s = Understand(Dialog, out p);
				odd = s != Sense.Strange ? 0L : odd == 0L ? Environment.TickCount64 : odd;
				if (odd != 0L && Environment.TickCount64 - odd < OddMs)
				{
					s = Sense.NotYet;
				}
				if (_ends != null || !IsWindow(Dialog) || s == Sense.Strange)
				{
					return _ends != null ? "given back: " + _ends : s == Sense.Strange ? "left to Windows, it has parts of the program" : "";
				}
				if (s == Sense.Clear)
				{
					break;
				}
				if (Environment.TickCount64 > until)
				{
					return "given back: it does not say where it is";
				}
				Thread.Sleep(6);
			}
			_clearAt = Stopwatch.GetTimestamp();
			odd = 0L;
			PickWish? wish = null;
			while ((wish = Read(p, program, out bool strange)) == null)
			{
				odd = !strange ? 0L : odd == 0L ? Environment.TickCount64 : odd;
				strange = strange && Environment.TickCount64 - odd >= OddMs;
				if (_ends != null || strange || Environment.TickCount64 > until || !IsWindow(Dialog))
				{
					return _ends != null ? "given back: " + _ends : strange ? "left to Windows, its kinds of files do not say what they are" : "given back: it does not answer";
				}
				Thread.Sleep(5);
			}
			_readAt = Stopwatch.GetTimestamp();
			odd = 0L;
			Ui(DispatcherPriority.Send, w => Tell(w, wish));
			long asked = Environment.TickCount64, heard = asked;
			bool waits = false, looked = false, away = false;
			int rereads = 0;
			while (true)
			{
				_wake.WaitOne(_shown ? 250 : 15);
				if (!IsWindow(Dialog))
				{
					return "the program closed it" + _pressing;
				}
				if (_ends != null)
				{
					return "given back: " + _ends;
				}
				if (_left && !_shown)
				{
					return "given back: ours is gone";
				}
				if (_drawn && !_shown && (_due != 0L ? Ms(_due, Stopwatch.GetTimestamp()) >= CalmMs : Environment.TickCount64 - asked > 800))
				{
					Sense last = Understand(Dialog, out Parts late);
					if (last == Sense.Strange)   // (what a program adds to a dialog for saving comes last)
					{
						odd = odd == 0L ? Environment.TickCount64 : odd;
						if (Environment.TickCount64 - odd >= OddMs)
						{
							return "left to Windows, it has parts of the program";
						}
						continue;
					}
					odd = 0L;
					if (rereads < 4 && last == Sense.Clear && Grown(p, late, wish))
					{
						rereads++;
						p = late;
						if (Read(p, program, out _) is { } whole)
						{
							wish = whole;
							_drawn = false;
							Ui(DispatcherPriority.Send, w => Tell(w, whole));
						}
						continue;
					}
					_ = DwmFlush();   // (what was drawn a moment ago is with Windows now)
					Look.Cloak(_handle, false);
					_shownAt = Stopwatch.GetTimestamp();
					_shown = true;
					Ui(DispatcherPriority.Send, w =>
					{
						Take(w);
						w.FirstKeys();
					});
				}
				if (!_shown)
				{
					if (_due == 0L && Environment.TickCount64 - asked > 1500)
					{
						return "given back: ours was not there in time";
					}
					continue;
				}
				if (!looked && _due != 0L)
				{
					looked = true;
					Sense s = Understand(Dialog, out Parts now);
					if (s == Sense.Strange)
					{
						Thread.Sleep(OddMs);
						s = Understand(Dialog, out now);
					}
					p = s == Sense.Clear ? now : p;
					if (s == Sense.Strange)
					{
						return "left to Windows, it has parts of the program";
					}
					if (p.Kind != PickKind.Save)
					{
						new Thread(AskSeveral) { IsBackground = true, Name = "File dialog, several" }.Start();
					}
				}
				if (_windows)
				{
					return "Windows' own was wanted";
				}
				if (_gaveUp || _left && _answer == null)
				{
					PostMessageW(Dialog, 0x0111u, 2, 0);   // WM_COMMAND, Cancel
					return Gone(3000) ? "nothing chosen" : "given back: it does not close";
				}
				if (_answer is { } a)
				{
					_answer = null;
					for (int i = 0; i < 200 && !Seen && IsWindow(Dialog); i++)
					{
						Thread.Sleep(15);   // (one that is not finished yet takes the name and forgets it)
					}
					_had = WindowsOf(_pid);
					_heard = false;
					if (!Fill(Dialog, p, a, _pid))
					{
						return IsWindow(Dialog) ? "given back: it does not take the name" : "the program closed it" + _pressing;
					}
					if (Taken(p, a))
					{
						return $"{a.Paths.Length} chosen{_pressing}";
					}
					if (_ends != null)
					{
						continue;
					}
					if (!_heard)
					{
						return "given back: it does not take the name" + _pressing;   // (it stands in its field)
					}
					if (_left)
					{
						continue;   // (closed while Windows asked, and the answer was no: nothing is chosen)
					}
					Ui(DispatcherPriority.Input, w =>
					{
						w.IsEnabled = true;
						Take(w);
						w.Anew();
					});
					continue;
				}
				// the window of the program was made small, and came back: ours with it
				bool gone = Owner != 0 && IsIconic(Owner) || !Seen && _due != 0L;
				if (gone != away)
				{
					away = gone;
					Ui(DispatcherPriority.Input, w => w.Visibility = gone ? Visibility.Hidden : Visibility.Visible);
				}
				// does the shell still answer?
				if (!waits)
				{
					waits = true;
					heard = Environment.TickCount64;
					Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate { waits = false; });
				}
				else if (Environment.TickCount64 - heard > HangMs)
				{
					return "given back: the shell does not answer";
				}
			}
		}

		// The list of kinds is the last thing Windows builds in a dialog for saving: is there more now than was read?
		private static bool Grown(Parts was, Parts now, PickWish wish)
		{
			if (now.Types != was.Types)
			{
				return true;
			}
			if (now.Kind != PickKind.Save)
			{
				return now.Types != 0 && wish.Types.Length == 0 && Send(now.Types, 0x0146u, 0, 0, 60) > 0;   // CB_GETCOUNT
			}
			return now.Types != 0 && Send(now.Types, 0x0146u, 0, 0, 60) is > 0 and long n && Math.Min(n, 400) != wish.Types.Length || Inside(now.Name) is { } name && name != wish.Name;
		}

		// What it asks for. null: it did not answer (yet), or (strange) it says something nobody here understands.
		private PickWish? Read(Parts p, string program, out bool strange)
		{
			strange = false;
			if (Inside(p.Name) is not string name)
			{
				return null;
			}
			PickWish w = new PickWish
			{
				Kind = p.Kind,
				Title = TextOf(Dialog) is { Length: > 0 } t ? t : p.Kind == PickKind.Save ? "Save as" : "Open",
				Button = TextOf(p.Ok).Replace("&&", "\u0001").Replace("&", "").Replace('\u0001', '&') is { Length: > 0 } b ? b : "OK",
				Name = name,
				Program = program,
				Over = _early.Over
			};
			if (p.Types != 0)
			{
				if (Rows(p.Types) is not string[] types)
				{
					return null;
				}
				long at = types.Length == 0 ? 0L : Send(p.Types, 0x0147u, 0, 0);   // CB_GETCURSEL
				if (at < 0)
				{
					return null;
				}
				(w.Types, w.Type) = (types, (int)at);
				if (p.Kind == PickKind.Save && types.Length > 0 && !types.Any(x => x.Contains("*.", StringComparison.Ordinal)))
				{
					strange = true;   // (it may as well be a list of the program)
					return null;
				}
			}
			w.Place = PlaceOf(p.Address) ?? LastPlace ?? FilePlace.Computer;
			return w;
		}

		// UI thread: made while the real one is still being built.
		private void Ready()
		{
			if (_over || _ends != null)
			{
				return;
			}
			try
			{
				FilesWindow.ForChoice(_early, _began, w =>
				{
					_ours = w;
					// (over a program that stays on top ours would otherwise open behind it, and the program would look as if it hung)
					w.Topmost = Above(Owner) || Above(Dialog);
					w.Closed += delegate
					{
						_left = true;
						_wake.Set();
					};
					w.Chose = a =>
					{
						LastPlace = a.Paths.Length > 0 ? Path.GetDirectoryName(a.Paths[0]) ?? LastPlace : LastPlace;
						_answer = a;
						_wake.Set();
					};
					w.WantsWindows = delegate
					{
						_windows = true;
						_wake.Set();
					};
					w.GaveUp = delegate
					{
						_gaveUp = true;
						_wake.Set();
					};
				});
				_handle = _ours!.Handle;
				_madeAt = Stopwatch.GetTimestamp();
			}
			catch (Exception ex)
			{
				Logger.Log("Choosing files: " + Why(ex));
				End("ours could not be made");
			}
		}

		// UI thread: and filled, as soon as it is known what is asked for.
		private void Tell(FilesWindow w, PickWish wish)
		{
			try
			{
				w.Tell(wish);
				w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate   // (after it is drawn)
				{
					_drawn = true;
					_wake.Set();
				});
			}
			catch (Exception ex)
			{
				Logger.Log("Choosing files: " + Why(ex));
				End("ours could not be filled");
			}
		}

		private static bool Above(nint h) => h != 0 && (GetWindowLongW(h, -20) & 8) != 0;   // WS_EX_TOPMOST

		// left: the real one is still there and is seen now: it gets the keyboard. Otherwise the program does.
		private void Close(bool left)
		{
			Dispatcher? d = Application.Current?.Dispatcher;
			if (d == null || d.HasShutdownStarted)
			{
				return;
			}
			d.BeginInvoke(DispatcherPriority.Send, (Action)delegate
			{
				if (_ours is { } w)
				{
					nint to = left ? Dialog : Owner;
					if (to != 0 && w.IsActive)
					{
						SetForegroundWindow(to);   // (before ours goes, while the front is still ours to give)
					}
					w.Close();
					_ours = null;
				}
			});
		}

		private bool Gone(int ms)
		{
			long until = Environment.TickCount64 + ms;
			while (IsWindow(Dialog))
			{
				if (Environment.TickCount64 > until)
				{
					return false;
				}
				Thread.Sleep(5);
			}
			return true;
		}

		// The button was pressed: the dialog goes, or asks something in a window of its own (replace it? there is no such file), which
		// is seen as always. True: it is gone. False: it stays, and something else can be chosen.
		// A press in the first moment of a dialog is sometimes not heard at all: when it is at rest and nothing came of it, once more.
		private bool Taken(Parts p, PickAnswer a)
		{
			int pressed = 1;
			long last = Environment.TickCount64, until = last + TakesMs;
			int patience = p.Kind == PickKind.Save ? 700 : 350;
			while (Environment.TickCount64 < until)
			{
				if (!IsWindow(Dialog))
				{
					return true;
				}
				if (Environment.TickCount64 - last > patience && !_heard && pressed < 4 && Send(Dialog, 0u, 0, 0, 60) >= 0 && Question(Dialog, _pid, _had) == 0)
				{
					pressed++;
					_pressing = $", its button pressed {pressed} times ({(IsWindowEnabled(p.Ok) ? "on" : "off")}, the name {(Inside(p.Name, 32000) == PickWish.Written(a.Paths) ? "stood" : "was gone")})";
					if (!Fill(Dialog, p, a, _pid, pressed))
					{
						return !IsWindow(Dialog);
					}
					last = Environment.TickCount64;
					until = last + TakesMs;
				}
				nint q = Question(Dialog, _pid, _had);
				if (q != 0)
				{
					_asks = true;
					_heard = true;   // (never again by itself)
					Ui(DispatcherPriority.Send, w =>
					{
						w.IsEnabled = false;
						SetForegroundWindow(q);
					});
					for (int i = 0; IsWindow(q) && IsWindowVisible(q) && IsWindow(Dialog) && _ends == null; i++)
					{
						if (i is 1 or 6)
						{
							Ui(DispatcherPriority.Send, w => SetWindowPos(w.Handle, q, 0, 0, 0, 0, 0x0013u));   // (the window of the program came up with its question: ours lies right below that)
						}
						Thread.Sleep(30);
					}
					_asks = false;
					until = Environment.TickCount64 + 500;   // (after "yes" it goes, after "no" it stays)
				}
				if (_ends != null)
				{
					return false;
				}
				Thread.Sleep(8);
			}
			return !IsWindow(Dialog);
		}

		private void AskSeveral()
		{
			bool several = Several(Dialog);
			Ui(DispatcherPriority.Input, w => w.KnowSeveral(several));
		}
	}

	private static string? LastPlace;   // where something was chosen last

	// The window in which a dialog asks something: another one of the same program that hangs from it, or (had: what was there before)
	// one that is new since the button was pressed.
	internal static nint Question(nint dialog, uint pid, HashSet<nint>? had = null)
	{
		nint found = 0;
		EnumWindows(delegate(nint h, nint _)
		{
			if (h == dialog || !IsWindowVisible(h) || (GetWindowLongW(h, -16) & 0x00C00000) != 0x00C00000)
			{
				return true;
			}
			GetWindowThreadProcessId(h, out uint by);
			if (by != pid)
			{
				return true;
			}
			if (had != null && !had.Contains(h))
			{
				found = h;
				return false;
			}
			nint o = GetWindow(h, 4u);
			for (int i = 0; i < 4 && o != 0; i++)
			{
				if (o == dialog)
				{
					found = h;
					return false;
				}
				o = GetWindow(o, 4u);
			}
			return true;
		}, 0);
		return found;
	}

	// The front for ours. The program had the last key or click, so Windows refuses it to the shell; after a movement of nothing by our
	// own hand it is allowed (as ShowScreen does it). UI thread.
	private static void Take(FilesWindow w)
	{
		nint h = w.Handle;
		if (GetForegroundWindow() == h || SetForegroundWindow(h) && GetForegroundWindow() == h)
		{
			return;
		}
		SendInput(1, new Input[1], Marshal.SizeOf<Input>());
		if (!SetForegroundWindow(h) || GetForegroundWindow() != h)
		{
			WindowUtil.ToFront(w);
			if (w.Topmost)
			{
				SetWindowPos(h, -1, 0, 0, 0, 0, 0x0013u);   // (the line above may have taken that from it)
			}
		}
	}

	private static HashSet<nint> WindowsOf(uint pid)
	{
		HashSet<nint> all = new HashSet<nint>();
		EnumWindows(delegate(nint h, nint _)
		{
			GetWindowThreadProcessId(h, out uint by);
			if (by == pid && IsWindowVisible(h))
			{
				all.Add(h);
			}
			return true;
		}, 0);
		return all;
	}

	// ----- telling it what was chosen

	// The kind of files first, then the name, then the button. False: it did not take it.
	// Never another kind when saving: the dialog puts its own name back after that, and the file would go to another place.
	// press: the first is as good as always the only one; each further one says it in another way.
	internal static bool Fill(nint dialog, Parts p, PickAnswer a, uint pid, int press = 1)
	{
		if (a.Type >= 0 && p.Kind == PickKind.Save)
		{
			return false;
		}
		if (a.Type >= 0 && p.Types != 0 && Send(p.Types, 0x0147u, 0, 0) != a.Type)
		{
			nint up = GetAncestor(p.Types, 1u);
			int id = GetDlgCtrlID(p.Types) & 0xFFFF;
			Send(up, 0x0111u, 7 << 16 | id, p.Types, 1500);   // all a list says when somebody picks in it: CBN_DROPDOWN, SELENDOK, SELCHANGE, CLOSEUP
			Send(p.Types, 0x014Eu, a.Type, 0);                // CB_SETCURSEL
			foreach (int said in new[] { 9, 1, 8 })
			{
				Send(up, 0x0111u, said << 16 | id, p.Types, 1500);
			}
			if (Send(p.Types, 0x0147u, 0, 0) != a.Type)
			{
				return false;
			}
		}
		string text = PickWish.Written(a.Paths);
		bool Stands() => Inside(p.Name, text.Length + 16) == text;
		for (int i = 0; ; i++)
		{
			if (SendMessageTimeoutW(p.Name, 0x000Cu, 0, text, 0x0002u, 2000u, out _) != 0 && Stands())   // WM_SETTEXT
			{
				for (int k = 0; k < 40 && !IsWindowEnabled(p.Ok); k++)
				{
					Thread.Sleep(15);
				}
				if (Stands())   // (never pressed with another name in it)
				{
					break;
				}
			}
			if (i == 3)
			{
				return false;
			}
			Thread.Sleep(40);
		}
		if (press > 1 || p.Kind == PickKind.Folder)
		{
			// WM_NEXTDLGCTL. In the field for a folder the same key means "go there"; on its button it means "this one".
			Send(dialog, 0x0028u, press == 3 ? p.Name : p.Ok, 1);
		}
		AllowSetForegroundWindow(pid);   // (a question of it comes to the front)
		return press == 2 ? PostMessageW(p.Ok, 0x00F5u, 0, 0) : PostMessageW(dialog, 0x0111u, 1, p.Ok);   // BM_CLICK, or WM_COMMAND of its button
	}

	// What a field holds; null: its program did not answer.
	private static string? Inside(nint field, int most = 4096)
	{
		StringBuilder b = new StringBuilder(most + 1);
		return SendMessageTimeoutW(field, 0x000Du, b.Capacity, b, 0x0002u, 1000u, out _) != 0 ? b.ToString() : null;
	}

	private static string[]? Rows(nint list)
	{
		long n = Send(list, 0x0146u, 0, 0);   // CB_GETCOUNT
		if (n < 0)
		{
			return null;
		}
		string[] all = new string[Math.Min(n, 400)];
		for (int i = 0; i < all.Length; i++)
		{
			long length = Send(list, 0x0149u, i, 0);   // CB_GETLBTEXTLEN
			StringBuilder b = new StringBuilder((int)Math.Clamp(length, 0, 20000) + 2);
			if (length < 0 || length < 20000 && SendMessageTimeoutW(list, 0x0148u, i, b, 0x0002u, Short, out _) == 0)
			{
				return null;
			}
			all[i] = b.Length > 0 ? b.ToString() : "Files";
		}
		return all;
	}

	private static long Send(nint h, uint what, nint w, nint l, uint ms = Short) => SendMessageTimeoutW(h, what, w, l, 0x0002u, ms, out nint said) != 0 ? said : -1;   // (SMTO_ABORTIFHUNG: a program that hangs holds nobody up)

	// ----- where it is

	// "Address: C:\Folder", or only the name of a folder Windows has a name for. null: not known here.
	internal static string? PlaceOf(string address)
	{
		int colon = address.IndexOf(": ", StringComparison.Ordinal);
		string at = (colon >= 0 ? address.Substring(colon + 2) : address).Trim();
		if (at.Length == 0)
		{
			return null;
		}
		string? to = null;
		if (Path.IsPathRooted(at))
		{
			to = at;
		}
		else
		{
			if (at.EndsWith(":)", StringComparison.Ordinal) && at.Length >= 4 && at[^4] == '(')
			{
				to = at[^3] + ":\\";   // "Local Disk (C:)"
			}
			to ??= Names().FirstOrDefault(n => n.Name.Equals(at, StringComparison.CurrentCultureIgnoreCase)).Path;
		}
		if (to == null)
		{
			return null;
		}
		if (to == FilePlace.Computer)
		{
			return to;
		}
		// (a drive of the network that is not there would take its time to say so)
		Task<bool> there = Task.Run(() => Directory.Exists(to));
		return there.Wait(300) && there.Result ? to.Length > 3 ? to.TrimEnd('\\') : to : null;
	}

	private static (string Name, string Path)[]? _names;

	// What Windows calls one's own folders, in its own language.
	private static (string Name, string Path)[] Names()
	{
		if (_names == null)
		{
			List<(string, string)> all = new List<(string, string)>();
			foreach (string p in FileKnown.All.Select(k => k.Path).Append(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)))
			{
				all.Add((Shown(p), p));
				all.Add((Path.GetFileName(p), p));
			}
			all.Add(("This PC", FilePlace.Computer));
			all.Add((Shown("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}"), FilePlace.Computer));
			_names = all.Where(x => x.Item1.Length > 0).ToArray();
		}
		return _names;
	}

	private static string Shown(string path)
	{
		Info i = default;
		if (path.StartsWith("::", StringComparison.Ordinal))
		{
			if (SHParseDisplayName(path, 0, out nint pidl, 0u, out _) != 0)
			{
				return "";
			}
			nint ok = SHGetFileInfoP(pidl, 0u, ref i, (uint)Marshal.SizeOf<Info>(), 0x208u);   // SHGFI_PIDL | SHGFI_DISPLAYNAME
			Marshal.FreeCoTaskMem(pidl);
			return ok != 0 ? i.Name : "";
		}
		return SHGetFileInfoW(path, 0u, ref i, (uint)Marshal.SizeOf<Info>(), 0x200u) != 0 ? i.Name : "";
	}

	private static string NameOf(string path)
	{
		try
		{
			string? said = path.Length > 0 ? FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() : null;
			return said is { Length: > 1 and < 40 } && !said.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? said : Path.GetFileNameWithoutExtension(path);
		}
		catch (Exception)
		{
			return "";
		}
	}

	// ----- one file or several

	// The dialog does not say it in its parts; its list of files does, to whoever asks as a screen reader does. Takes a moment: on a
	// thread of its own, after ours is there.
	internal static unsafe bool Several(nint dialog)
	{
		nint list = 0;
		EnumChildWindows(dialog, delegate(nint c, nint _)
		{
			if (ClassOf(c) == "DirectUIHWND" && ClassOf(GetAncestor(c, 1u)) == "SHELLDLL_DefView")
			{
				list = c;
				return false;
			}
			return true;
		}, 0);
		if (list == 0)
		{
			return false;
		}
		int began = CoInitializeEx(0, 0u);
		nint ui = 0, root = 0, which = 0, items = 0;
		bool several = false;
		try
		{
			Guid cls = new Guid("ff48dba4-60ef-4201-aa87-54103eef594e"), face = new Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");
			if (CoCreateInstance(ref cls, 0, 1u, ref face, out ui) != 0 || ui == 0)
			{
				return false;
			}
			void** v = *(void***)ui;
			if (((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)v[6])(ui, list, &root) != 0 || root == 0)   // ElementFromHandle
			{
				return false;
			}
			byte* yes = stackalloc byte[24];
			new Span<byte>(yes, 24).Clear();
			(*(short*)yes, *(short*)(yes + 8)) = (11, -1);   // VT_BOOL, true
			if (((delegate* unmanaged[Stdcall]<nint, int, byte*, nint*, int>)v[23])(ui, 30037, yes, &which) != 0 || which == 0)   // CreatePropertyCondition: it has a selection
			{
				return false;
			}
			if (((delegate* unmanaged[Stdcall]<nint, int, nint, nint*, int>)(*(void***)root)[5])(root, 7, which, &items) != 0 || items == 0)   // FindFirst, in all of it
			{
				return false;
			}
			byte* said = stackalloc byte[24];
			new Span<byte>(said, 24).Clear();
			if (((delegate* unmanaged[Stdcall]<nint, int, byte*, int>)(*(void***)items)[10])(items, 30060, said) == 0)   // can several be chosen
			{
				several = *(short*)said == 11 && *(short*)(said + 8) != 0;
			}
			return several;
		}
		catch (Exception ex)
		{
			Logger.Log("Choosing files, one or several: " + Why(ex));
			return false;
		}
		finally
		{
			foreach (nint x in new[] { items, which, root, ui })
			{
				if (x != 0)
				{
					Marshal.Release(x);
				}
			}
			if (began >= 0)
			{
				CoUninitialize();
			}
		}
	}

	// ----- Windows

	private static string ClassOf(nint h)
	{
		if (h == 0)
		{
			return "";
		}
		Span<char> b = stackalloc char[64];
		int n = GetClassNameW(h, ref MemoryMarshal.GetReference(b), b.Length);
		return n > 0 ? new string(b.Slice(0, n)) : "";
	}

	// (what Windows itself keeps of it: nobody is asked)
	private static string TextOf(nint h)
	{
		StringBuilder b = new StringBuilder(1024);
		return InternalGetWindowText(h, b, b.Capacity) > 0 ? b.ToString() : "";
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Box { public int Left, Top, Right, Bottom; }

	[StructLayout(LayoutKind.Sequential)]
	private struct Msg { public nint Window; public uint What; public nint W, L; public uint Time; public int X, Y; }

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct Info
	{
		public nint Icon;
		public int Index;
		public uint Attributes;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Input { public int Kind; public int Gap; public int X, Y; public uint Data, Flags, Time; public nint Extra; }   // (kind 0: the mouse)

	private delegate bool EnumProc(nint h, nint l);

	private delegate void HookProc(nint hook, uint what, nint window, int item, int child, uint thread, uint time);

	[DllImport("dwmapi.dll")]
	private static extern int DwmFlush();

	[DllImport("user32.dll")]
	private static extern nint SetWinEventHook(uint from, uint to, nint module, HookProc proc, uint process, uint thread, uint flags);

	[DllImport("user32.dll")]
	private static extern bool UnhookWinEvent(nint hook);

	[DllImport("user32.dll")]
	private static extern int GetMessageW(out Msg m, nint h, uint from, uint to);

	[DllImport("user32.dll")]
	private static extern bool PeekMessageW(out Msg m, nint h, uint from, uint to, uint how);

	[DllImport("user32.dll")]
	private static extern bool PostThreadMessageW(uint thread, uint what, nint w, nint l);

	[DllImport("kernel32.dll")]
	private static extern uint GetCurrentThreadId();

	[DllImport("user32.dll")]
	private static extern bool EnumWindows(EnumProc each, nint l);

	[DllImport("user32.dll")]
	private static extern bool EnumChildWindows(nint h, EnumProc each, nint l);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassNameW(nint h, ref char name, int most);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int InternalGetWindowText(nint h, StringBuilder text, int most);

	[DllImport("user32.dll")]
	private static extern nint GetDlgItem(nint h, int id);

	[DllImport("user32.dll")]
	private static extern int GetDlgCtrlID(nint h);

	[DllImport("user32.dll")]
	private static extern nint GetAncestor(nint h, uint which);

	[DllImport("user32.dll")]
	private static extern nint GetWindow(nint h, uint which);

	[DllImport("user32.dll")]
	private static extern int GetWindowLongW(nint h, int i);

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint h, out uint pid);

	[DllImport("user32.dll")]
	private static extern bool IsWindow(nint h);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint h);

	[DllImport("user32.dll")]
	private static extern bool IsWindowEnabled(nint h);

	[DllImport("user32.dll")]
	private static extern bool IsIconic(nint h);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint h, out Box r);

	[DllImport("user32.dll")]
	private static extern bool SetForegroundWindow(nint h);

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern bool SetWindowPos(nint h, nint below, int x, int y, int w, int t, uint how);

	[DllImport("user32.dll")]
	private static extern uint SendInput(uint count, Input[] what, int size);

	[DllImport("user32.dll")]
	private static extern bool AllowSetForegroundWindow(uint pid);

	[DllImport("user32.dll")]
	private static extern bool PostMessageW(nint h, uint what, nint w, nint l);

	[DllImport("user32.dll")]
	private static extern nint SendMessageTimeoutW(nint h, uint what, nint w, nint l, uint how, uint ms, out nint said);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint SendMessageTimeoutW(nint h, uint what, nint w, string l, uint how, uint ms, out nint said);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint SendMessageTimeoutW(nint h, uint what, nint w, StringBuilder l, uint how, uint ms, out nint said);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern nint SHGetFileInfoW(string path, uint attributes, ref Info i, uint size, uint what);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW")]
	private static extern nint SHGetFileInfoP(nint pidl, uint attributes, ref Info i, uint size, uint what);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern int SHParseDisplayName(string name, nint context, out nint pidl, uint ask, out uint attributes);

	[DllImport("ole32.dll")]
	private static extern int CoInitializeEx(nint nothing, uint how);

	[DllImport("ole32.dll")]
	private static extern void CoUninitialize();

	[DllImport("ole32.dll")]
	private static extern int CoCreateInstance(ref Guid cls, nint outer, uint where, ref Guid face, out nint made);
}
