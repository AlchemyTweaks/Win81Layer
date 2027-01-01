#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// --activitytest <dir> rough|leaks [page]|numbers: the window under rough hands, opened and closed again and again, and its numbers
// beside work of a known size. Never presses what ends, starts, saves or opens something.
internal static partial class SeasonalDiagnostics
{
	// Everything our own code threw, also what was caught.
	private sealed class Faults : IDisposable
	{
		private readonly Dictionary<string, int> _seen = new Dictionary<string, int>();

		[ThreadStatic] private static bool _in;

		internal Faults() => AppDomain.CurrentDomain.FirstChanceException += On;

		private void On(object? s, FirstChanceExceptionEventArgs e)
		{
			if (_in)
			{
				return;
			}
			_in = true;
			try
			{
				string at = new StackTrace(1, false).GetFrames().Select(f => f.GetMethod()).FirstOrDefault(m => m?.DeclaringType?.Namespace == "Win81Layer" && m.DeclaringType != typeof(Faults) && m.DeclaringType.DeclaringType != typeof(Faults)) is MethodBase m ? m.DeclaringType!.Name + "." + m.Name : "?";
				string key = at + ": " + e.Exception.GetType().Name + " " + e.Exception.Message.Split('\n')[0].Trim();
				lock (_seen)
				{
					_seen[key] = _seen.GetValueOrDefault(key) + 1;
				}
			}
			catch
			{
			}
			finally
			{
				_in = false;
			}
		}

		internal string[] All()
		{
			lock (_seen)
			{
				return _seen.OrderByDescending(s => s.Value).Select(s => s.Value + " x " + s.Key).ToArray();
			}
		}

		public void Dispose() => AppDomain.CurrentDomain.FirstChanceException -= On;
	}

	private static IEnumerable<T> Within<T>(DependencyObject at) where T : DependencyObject
	{
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
		{
			DependencyObject c = VisualTreeHelper.GetChild(at, i);
			if (c is T t)
			{
				yield return t;
			}
			foreach (T d in Within<T>(c))
			{
				yield return d;
			}
		}
	}

	private static readonly MethodInfo Press = typeof(ToggleButton).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!;

	private static void Type(Window w, UIElement to, Key k)
	{
		if (PresentationSource.FromVisual(w) is PresentationSource from)
		{
			to.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, from, Environment.TickCount, k) { RoutedEvent = Keyboard.KeyDownEvent });
		}
	}

	private static ActivityWindow Aside(string page)
	{
		ActivityWindow w = new ActivityWindow(page) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000.0, Top = -9000.0, ShowActivated = false, ShowInTaskbar = false };
		((Window)w).Show();
		return w;
	}

	private static int RunActivityRough(string outDir)
	{
		Notes n = new Notes(Path.Combine(outDir, "activity-rough.txt"));
		SettingsStore.DiagnosticsOverride = SettingsStore.Load();
		using Faults faults = new Faults();
		List<string> loose = new List<string>();
		DispatcherUnhandledExceptionEventHandler caught = delegate(object _, DispatcherUnhandledExceptionEventArgs e)
		{
			loose.Add(e.Exception.GetType().Name + " " + e.Exception.Message + " @ " + (e.Exception.StackTrace ?? "").Split('\n').FirstOrDefault(l => l.Contains("Win81Layer"))?.Trim());
			e.Handled = true;
		};
		Application.Current.DispatcherUnhandledException += caught;
		Process child = Quiet(Environment.GetFolderPath(Environment.SpecialFolder.System) + @"\cmd.exe", "/d /c ping.exe -n 120 127.0.0.1");
		string doing = "";
		try
		{
			// settings of another version, or damaged
			string[] kept =
			{
				"size=abcxdef\npage=Nothing\nprocesses=99:-5:1;foo;;\nlive=,,,\nservices=0:99999,0:1,77:3|--9\nevery=0\nontop=x\nlivekinds=0123456789\n===\n\n",
				"size=999999x1\npage=\nprocesses=|\nlive=0:NaN|0\nconnections=0:1e308,1:-3|5\nevery=-7\ninside=9",
				"size=640x\npage=Processes\nprocesses=" + string.Join(",", Enumerable.Range(0, 60).Select(i => i + ":2000")) + "|59\nevery=99999999999",
				new string('=', 5000)
			};
			foreach (string k in kept)
			{
				doing = "damaged settings " + Array.IndexOf(kept, k);
				SettingsStore.DiagnosticsOverride.ActivityKept = k;
				ActivityWindow.QaForget();
				ActivityWindow w = Aside(null!);
				Until(() => false, 350);
				foreach (string p in ActivityWindow.QaPages)
				{
					w.Open(p);
					w.UpdateLayout();
				}
				n.Check(doing, w.ActualWidth >= 600.0 && w.ActualHeight >= 400.0 && loose.Count == 0, $"{w.ActualWidth:0}x{w.ActualHeight:0} {string.Join(" / ", loose)}");
				loose.Clear();
				w.Close();
			}

			// the curves of each processor, in a window that has just been opened at that page
			doing = "each processor";
			SettingsStore.DiagnosticsOverride.ActivityKept = "page=Performance\neach=1";
			ActivityWindow.QaForget();
			ActivityWindow first = Aside(null!);
			PerformancePage curves = first.QaPage<PerformancePage>("Performance");
			Until(() => curves.QaMeter != null, 4000);
			int atOnce = curves.QaCurves;
			Until(() => false, 2300);
			n.Check("each processor has its curve from the first reading", atOnce == Environment.ProcessorCount && curves.QaCurves == atOnce, $"{atOnce} then {curves.QaCurves} of {Environment.ProcessorCount}");
			first.Close();
			SettingsStore.DiagnosticsOverride.ActivityKept = "";
			ActivityWindow.QaForget();

			string[] words = { "a", "*", "[", "\\", "(", "\"", "%", "-", " - -", "α", "\U0001F600", "  ", new string('x', 3000), "zzzz no such thing", "0", "chrome -cache", "" };
			(double, double)[] sizes = { (640.0, 420.0), (3000.0, 1600.0), (861.0, 500.0), (859.0, 700.0), (1040.0, 700.0) };
			Key[] keys = { Key.Down, Key.Down, Key.End, Key.Down, Key.PageUp, Key.Home, Key.Up, Key.PageDown, Key.Right, Key.Left, Key.Space, Key.F5, Key.Escape };
			ActivityWindow big = Aside("Programs");
			Until(() => false, 700);
			foreach (string name in ActivityWindow.QaPages)
			{
				Stopwatch sw = Stopwatch.StartNew();
				ActivityPage page = big.Open(name);
				Until(() => false, name == "Processes" ? 900 : 450);
				if (page is LivePage l)
				{
					l.Begin();
					Until(() => l.QaCount > 200, 2500);
				}
				int steps = 0;
				double worst = 0.0;
				string worstAt = "";
				void Step(string what, Action act)
				{
					doing = name + ": " + what;
					Stopwatch one = Stopwatch.StartNew();
					act();
					big.UpdateLayout();
					Until(() => false, 1);
					double took = one.Elapsed.TotalMilliseconds;
					steps++;
					if (took > worst)
					{
						(worst, worstAt) = (took, what);
					}
				}
				Sheet[] sheets = Within<Sheet>(page).ToArray();
				foreach (Sheet s in sheets)
				{
					foreach (int at in new[] { 0, s.Source.Count - 1, s.Source.Count / 2 })
					{
						if (at >= 0 && at < s.Source.Count)
						{
							Step("select " + at, () => s.Select(s.Source.Key(at), true));
							Step("menu " + at, () => s.Menu?.Invoke());
						}
					}
					foreach (Key k in keys)
					{
						Step("key " + k, () => Type(big, s.Focusable, k));
					}
					if (!s.InOrder)
					{
						foreach (SheetColumn c in s.Columns.ToArray())
						{
							foreach (bool up in new[] { true, false })
							{
								Step("sort by " + c.Title, () => { s.Sort = c.Kind; s.Up = up; s.Sorted?.Invoke(); });
							}
						}
					}
					foreach (int round in new[] { 0, 1 })
					{
						foreach (MenuItem i in s.ColumnsMenu().Items.OfType<MenuItem>().SelectMany(i => i.Items.Count > 0 ? i.Items.OfType<MenuItem>() : new[] { i }).ToArray())
						{
							Step("column " + i.Header, () => i.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, i)));
						}
					}
				}
				if (name != "Find")   // (every word there starts a search through the whole PC)
				{
					foreach (string word in words)
					{
						Step("search " + (word.Length > 20 ? word.Length + " letters" : word), () => big.Search(word));
					}
				}
				foreach (int round in new[] { 0, 1 })
				{
					foreach (ToggleButton b in Within<ToggleButton>(page).Where(b => b.IsVisible && b.IsEnabled).ToArray())
					{
						Step("chip " + ((b.Content as TextBlock)?.Text ?? b.Name), () => Press.Invoke(b, null));
						Until(() => false, 60);
					}
				}
				foreach ((double wide, double high) in sizes)
				{
					Step($"size {wide}x{high}", () => { big.Width = wide; big.Height = high; });
				}
				if (page is PerformancePage perf)
				{
					foreach (string part in perf.QaParts.Split(" | ").Select(x => x.Split('=')[0]).Append("no such part"))
					{
						Step("part " + part, () => perf.Choose(part));
						Until(() => false, 120);
					}
				}
				if (page is LivePage saving)
				{
					saving.QaLive.Stop();
					string csv = Path.Combine(outDir, "saved.csv"), said = "";
					int lines = saving.QaCount;
					Stopwatch ui = Stopwatch.StartNew();
					saving.QaSave(csv, s => said = s);
					double held = ui.Elapsed.TotalMilliseconds;
					Until(() => said.Length > 0, 8000);
					string[] file = File.ReadAllLines(csv);
					n.Check("saved", file.Length == lines + 1 && file[0].StartsWith("\"Time\"", StringComparison.Ordinal) && file.All(l => l.Count(c => c == '"') % 2 == 0), $"{file.Length} lines for {lines}; the window waited {held:0} ms");
					File.Delete(csv);   // (what this PC does is nobody's business)
				}
				n.Check(name, loose.Count == 0, $"{steps} steps in {sw.Elapsed.TotalSeconds:0.0} s, the longest {worst:0} ms ({worstAt}); {string.Join(" / ", loose.Distinct())}");
				loose.Clear();
			}

			// programs that come and go while one is chosen
			doing = "coming and going";
			ProcessesPage all = big.QaPage<ProcessesPage>("Processes");
			all.ShowPid((uint)child.Id);
			Until(() => all.QaDepth((uint)child.Id) >= 0, 3000);
			Sheet list = Within<Sheet>(all).First();
			object? chosen = list.Focused;
			for (int i = 0; i < 25; i++)
			{
				Process.Start(new ProcessStartInfo("cmd.exe", "/d /c exit") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
				Until(() => false, 100);
			}
			n.Check("chosen stays", chosen != null && Equals(chosen, list.Focused) && list.Selected.Count == 1 && loose.Count == 0, string.Join(" / ", loose));
			// what is marked is what the menus and buttons work on
			doing = "choosing";
			list.Take(2, ModifierKeys.None);
			object? one = list.Focused;
			list.Take(5, ModifierKeys.Control);
			object? two = list.Focused;
			list.Take(5, ModifierKeys.Control);   // away again
			n.Check("taken away", one != null && !Equals(one, two) && Equals(list.Focused, one) && list.Selected.Count == 1);
			list.Take(6, ModifierKeys.Shift);
			int many = list.Selected.Count;
			big.Search("no program is called this");
			Until(() => false, 700);
			int hidden = list.Selected.Count;
			big.Search("");
			Until(() => all.QaLines > 20, 3000);
			n.Check("hidden ones are not chosen", many >= 2 && hidden == 0 && list.Selected.Count == 0, $"{many} chosen, {hidden} after a search that hides them");
			n.Check("names in the question", ProcessesPage.Names(new[] { "a" }) == "a" && ProcessesPage.Names(new[] { "a", "b" }) == "a and b" && ProcessesPage.Names(new[] { "a", "a" }) == "a (2)" && ProcessesPage.Names(new[] { "a", "b", "c", "d", "d", "e" }) == "a, b, c and 3 more", ProcessesPage.Names(new[] { "a", "b", "c", "d", "d", "e" }));
			n.Check("a cell of a file", Sheet.Csv("=1+1") == "\"'=1+1\"" && Sheet.Csv("-5") == "\"-5\"" && Sheet.Csv("a\"b") == "\"a\"\"b\"" && Sheet.Csv("-x") == "\"'-x\"");
			PerformancePage early = big.QaPage<PerformancePage>("Performance");
			early.Choose("disk0");
			Until(() => early.QaOn.StartsWith("disk", StringComparison.Ordinal), 3000);
			string asked = early.QaOn;
			early.Choose("net");
			Until(() => early.QaOn.StartsWith("net", StringComparison.Ordinal), 3000);
			n.Check("the part asked for", asked.StartsWith("disk", StringComparison.Ordinal) && early.QaOn.StartsWith("net", StringComparison.Ordinal), asked + ", " + early.QaOn[..3]);

			// light and dark changed under it
			doing = "another theme";
			big.Open("Services");
			ActivityWindow.QaLive = big;
			bool dark = big.QaNow.Dark;
			(double, double) place = (big.Left, big.Top);
			bool active = big.IsActive;
			ShellTheme.ForceForTest(!dark);
			Until(() => ActivityWindow.QaLive != big && ActivityWindow.QaLive != null, 4000);
			ActivityWindow? other = ActivityWindow.QaLive;
			n.Check("another theme", big.Over && other != null && other.QaNow == ("Services", !dark) && (other.Left, other.Top) == place && other.IsActive == active, $"{other?.QaNow} at {other?.Left}, {other?.Top}, before {place}; active {active}, {other?.IsActive}");
			big = other!;
			ShellTheme.ForceForTest(dark);
			Until(() => ActivityWindow.QaLive != big && ActivityWindow.QaLive != null, 4000);
			big = ActivityWindow.QaLive!;
			ActivityWindow.QaLive = null;
			all = big.QaPage<ProcessesPage>("Processes");
			all.ShowPid((uint)child.Id);
			Until(() => all.QaDepth((uint)child.Id) >= 0, 5000);
			list = Within<Sheet>(all).First();
			child.Kill(true);
			Until(() => all.QaDepth((uint)child.Id) < 0, 6000);
			n.Check("chosen ends", all.QaDepth((uint)child.Id) < 0 && loose.Count == 0, $"still chosen {list.Selected.Count}; {string.Join(" / ", loose)}");
			big.WindowState = WindowState.Minimized;
			Until(() => false, 300);
			big.WindowState = WindowState.Normal;
			Until(() => false, 300);
			// closed in the middle of a reading
			all.Tick();
			big.Close();
			Until(() => false, 800);
			n.Check("closed while reading", loose.Count == 0, string.Join(" / ", loose));
		}
		catch (Exception ex)
		{
			n.Check("ran to the end", false, doing + ": " + ex);
		}
		finally
		{
			Application.Current.DispatcherUnhandledException -= caught;
			SettingsStore.DiagnosticsOverride = null;
			try { child.Kill(true); } catch { }
			child.Dispose();
		}
		foreach (string f in faults.All().Take(30))
		{
			n.Say("INFO thrown: " + f);
		}
		n.Say(n.Bad == 0 ? "ALL PASS" : n.Bad + " FAILED");
		return n.Bad == 0 ? 0 : 1;
	}

	[DllImport("user32.dll")] private static extern int GetGuiResources(nint process, int which);

	// only: one page, more often
	private static int RunActivityLeaks(string outDir, string? only)
	{
		Notes n = new Notes(Path.Combine(outDir, "activity-leaks.txt"));
		App.ApplyProcessRenderMode(new AppSettings { ProcessSoftwareRender = true });   // as the shell draws; the graphics driver alone goes up and down by 10 MB
		SettingsStore.DiagnosticsOverride = SettingsStore.Load();
		SettingsStore.DiagnosticsOverride.ActivityKept = "";
		ActivityWindow.QaForget();
		using Process own = Process.GetCurrentProcess();
		List<WeakReference> windows = new List<WeakReference>();
		List<(long Private, long Heap, int Handles, int Threads, int Gdi, int User)> after = new List<(long, long, int, int, int, int)>();
		(long, long, int, int, int, int) Now()
		{
			for (int i = 0; i < 2; i++)
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
			}
			GC.Collect();
			own.Refresh();
			return (own.PrivateMemorySize64, GC.GetTotalMemory(false), own.HandleCount, own.Threads.Count, GetGuiResources(own.Handle, 0), GetGuiResources(own.Handle, 1));
		}
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
		void Once()
		{
			ActivityWindow w = Aside(only ?? "Programs");
			windows.Add(new WeakReference(w));
			foreach (string p in only == null ? ActivityWindow.QaPages : new[] { only })
			{
				ActivityPage page = w.Open(p);
				if (page is LivePage l)
				{
					l.Begin();
				}
				Until(() => false, 220);
				if (page is ProcessesPage all)
				{
					all.ShowPid((uint)Environment.ProcessId);
					all.QaPane.Choose(ProcessPane.Tab.Modules);
					Until(() => false, 300);
				}
			}
			w.Close();
		}
		try
		{
			after.Add(Now());
			n.Say($"INFO before: private {after[0].Private / 1048576.0:0.0} MB, heap {after[0].Heap / 1048576.0:0.0} MB, handles {after[0].Handles}, threads {after[0].Threads}");
			int times = only == null ? 20 : 32, warm = only == null ? 8 : 4;   // by then every thread of the pool is there, with the handles and windows COM gives each
			for (int i = 0; i < times; i++)
			{
				Once();
				Until(() => false, only == null ? 500 : 250);
				after.Add(Now());
				(long p, long heap, int h, int t, int g, int u) = after[^1];
				if (only == null || i % 4 == 3) n.Say($"INFO after {i + 1}: private {p / 1048576.0:0.0} MB, heap {heap / 1048576.0:0.0} MB, handles {h}, threads {t}, gdi {g}, user {u}, windows alive {windows.Count(x => x.IsAlive)}");
			}
			(long Private, long Heap, int Handles, int Threads, int Gdi, int User) a = after[warm], b = after[^1];
			// the slope through all of them says more than two of them do
			(double, double)[] line = after.Skip(warm).Select((x, i) => ((double)i, x.Private / 1024.0)).ToArray();
			double mx = line.Average(x => x.Item1), my = line.Average(x => x.Item2), slope = line.Sum(x => (x.Item1 - mx) * (x.Item2 - my)) / line.Sum(x => (x.Item1 - mx) * (x.Item1 - mx));
			n.Say($"INFO private memory grows {slope:0} KB an opening ({only ?? "all pages"})");
			Until(() => false, 1500);
			Now();
			n.Check("windows let go", windows.Count(x => x.IsAlive) <= 1, windows.Count(x => x.IsAlive) + " of " + windows.Count + " still alive");
			n.Check("heap", b.Heap - a.Heap < 3 * 1048576, $"{(b.Heap - a.Heap) / 1048576.0:0.0} MB more");
			n.Check("private memory", slope < 500.0, $"{(b.Private - a.Private) / 1048576.0:0.0} MB more in {after.Count - 1 - warm} openings");
			n.Check("handles", b.Handles - a.Handles < 40, $"{b.Handles - a.Handles} more");
			n.Check("drawing objects", b.Gdi - a.Gdi < 10 && b.User - a.User < 10, $"gdi {b.Gdi - a.Gdi}, user {b.User - a.User}");
		}
		finally
		{
			SettingsStore.DiagnosticsOverride = null;
		}
		n.Say(n.Bad == 0 ? "ALL PASS" : n.Bad + " FAILED");
		return n.Bad == 0 ? 0 : 1;
	}

	private static int RunActivityNumbers(string outDir)
	{
		Notes n = new Notes(Path.Combine(outDir, "activity-numbers.txt"));
		string file = Path.Combine(Path.GetTempPath(), "Win81Layer numbers " + Environment.ProcessId + ".bin");
		uint me = (uint)Environment.ProcessId;
		try
		{
			using ProcessModel model = new ProcessModel();
			model.Net.Wanted = true;
			using ActivityModel programs = new ActivityModel();
			using PcMeter pc = new PcMeter();
			Proc Me() => model.All.Values.First(p => p.Row.Pid == me);
			void Look() => model.Take(model.Read(false, true, false)!);
			Look();
			Look();
			programs.Read();
			pc.Read();
			Thread.Sleep(1000);

			// what each part of a look costs
			double Cost(Action act)
			{
				act();
				List<double> t = new List<double>();
				for (int i = 0; i < 9; i++)
				{
					Thread.Sleep(40);
					long at = Stopwatch.GetTimestamp();
					act();
					t.Add(Stopwatch.GetElapsedTime(at).TotalMilliseconds);
				}
				return t.OrderBy(x => x).ElementAt(4);
			}
			using (ProcessTable table = new ProcessTable())
			using (GpuMeter gpu = new GpuMeter())
			{
				uint[] pids = model.All.Values.Select(p => p.Row.Pid).Where(p => p > 4u).ToArray();
				HashSet<uint> a = new HashSet<uint>(), b = new HashSet<uint>();
				n.Say($"INFO one look, median ms: list {Cost(() => table.Refresh()):0.0}, saving state {Cost(() => { foreach (uint p in pids) { SlipstreamEase.StateOf(p); } }):0.0}, desktop objects {Cost(() => { foreach (uint p in pids) { ProcessFacts.Objects(p); } }):0.0}, windows {Cost(() => ActivityModel.Shown(a, b)):0.0}, "
					+ $"graphics {Cost(() => gpu.Read()):0.0}, services {Cost(() => ServiceTable.Hosted()):0.0}, whole without graphics {Cost(() => model.Read(false, false, false)):0.0}, with {Cost(() => model.Read(true, false, false)):0.0}, taking it {Cost(() => model.Take(model.Read(false, false, false)!)):0.0}, "
					+ $"Programs {Cost(() => programs.Read()):0.0}, Performance {Cost(() => pc.Read()):0.0}, Connections {Cost(() => NetTable.Read()):0.0}, Services page {Cost(() => ServiceTable.Read()):0.0}");
			}

			// how long starting and stopping a recording takes, and whether the last thing before the stop is still in it
			using (LiveEvents live = new LiveEvents())
			{
				foreach (int round in new[] { 1, 2, 3 })
				{
					Stopwatch w = Stopwatch.StartNew();
					int error = live.Start(false);
					double began = w.Elapsed.TotalMilliseconds;
					Thread.Sleep(400);
					string last = file + ".last" + round;
					Process.Start(new ProcessStartInfo("cmd.exe", "/d /c echo x>\"" + last + "\"") { UseShellExecute = false, CreateNoWindow = true })!.WaitForExit(5000);
					w.Restart();
					live.Stop();
					double ended = w.Elapsed.TotalMilliseconds;
					bool there = false;
					while (!there && w.ElapsedMilliseconds < 3000)
					{
						for (long i = live.From; i < live.Next && !there; i++)
						{
							there = live.Get(i, out LiveEvent e) && e.Op == LiveOp.WriteFile && e.Path.EndsWith(Path.GetFileName(last), StringComparison.OrdinalIgnoreCase);
						}
						Thread.Sleep(5);
					}
					n.Check("recording " + round, error == 0 && there && !live.Running, $"start {began:0.0} ms, stop {ended:0.0} ms, the last write came {w.Elapsed.TotalMilliseconds:0} ms after the stop, {live.Next} events, lost {live.Lost}");
					try { File.Delete(last); } catch { }
				}
			}

			// three processors busy for three seconds
			bool stop = false;
			Thread[] busy = Enumerable.Range(0, 3).Select(_ => new Thread(() => { while (!Volatile.Read(ref stop)) { } }) { IsBackground = true }).ToArray();
			Look();
			programs.Read();
			pc.Read();
			foreach (Thread t in busy)
			{
				t.Start();
			}
			using Process own = Process.GetCurrentProcess();
			TimeSpan c0 = own.TotalProcessorTime;
			Stopwatch sw = Stopwatch.StartNew();
			Thread.Sleep(3000);
			Look();
			double real = (own.TotalProcessorTime - c0).TotalMilliseconds / sw.Elapsed.TotalMilliseconds / Environment.ProcessorCount;
			own.Refresh();
			real = (own.TotalProcessorTime - c0).TotalMilliseconds / sw.Elapsed.TotalMilliseconds / Environment.ProcessorCount;
			ActivityModel.Reading r = programs.Read()!;
			pc.Read();
			Volatile.Write(ref stop, true);
			double app = r.Apps.First(a => a.Rows.Any(x => x.Pid == me)).Cpu, sum = model.All.Values.Sum(p => p.Cpu);
			n.Check("processor of a program", Math.Abs(Me().Cpu - real) < 0.02 && Math.Abs(app - real) < 0.03, $"Windows says {real * 100.0:0.0} %, Processes {Me().Cpu * 100.0:0.0} %, Programs {app * 100.0:0.0} %");
			n.Check("processor of the PC", pc.Cpu >= real - 0.02 && Math.Abs(pc.Cpu - r.Cpu) < 0.06 && sum is > 0.8 and < 1.05, $"Performance {pc.Cpu * 100.0:0.0} %, Programs {r.Cpu * 100.0:0.0} %, all processes with idle {sum * 100.0:0.0} %");

			// the same few seconds, as Windows' own counters have them
			using (Pdh own2 = new Pdh())
			using (ActivityModel other = new ActivityModel())
			{
				nint cpu = own2.Add(@"\Processor Information(_Total)\% Processor Time"), free = own2.Add(@"\Memory\Available Bytes"), disks = own2.Add(@"\PhysicalDisk(_Total)\Disk Bytes/sec"), count = own2.Add(@"\System\Processes"),
					each = own2.Add(@"\Process(*)\Working Set - Private"), down = own2.Add(@"\Network Interface(*)\Bytes Received/sec");
				bool over = false;
				Thread work = new Thread((ThreadStart)delegate
				{
					byte[] some = new byte[4 << 20];
					Random.Shared.NextBytes(some);
					using FileStream f = new FileStream(file + "2", FileMode.Create, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.WriteThrough | FileOptions.DeleteOnClose);
					while (!Volatile.Read(ref over))
					{
						f.Position = 0;
						f.Write(some);
					}
				}) { IsBackground = true };
				work.Start();
				Thread.Sleep(300);
				own2.Collect();
				other.Read();
				Thread.Sleep(3000);
				own2.Collect();
				ActivityModel.Reading now = other.Read()!;
				Volatile.Write(ref over, true);
				work.Join();
				double theirs = own2.Value(cpu) / 100.0, used = now.MemoryAll - own2.Value(free), disk = own2.Value(disks), sum2 = 0.0;
				own2.All(each, delegate(ReadOnlySpan<char> who, double v) { if (!who.SequenceEqual("_Total") && !who.SequenceEqual("Idle")) { sum2 += v; } });
				double ours = now.Apps.Sum(a => (double)a.Memory);
				n.Check("as Windows: processor", Math.Abs(now.Cpu - theirs) < 0.03, $"{now.Cpu * 100.0:0.0} %, Windows {theirs * 100.0:0.0} %");
				n.Check("as Windows: memory", Math.Abs(now.MemoryUsed - used) < now.MemoryAll * 0.01, $"{now.MemoryUsed / 1048576.0:0} MB in use, Windows {used / 1048576.0:0} MB");
				n.Check("as Windows: memory of the programs", Math.Abs(ours - sum2) < sum2 * 0.03, $"{ours / 1048576.0:0} MB all together, Windows {sum2 / 1048576.0:0} MB");
				n.Check("as Windows: disks", disk > 1048576.0 && Math.Abs(now.Io - disk) < disk * 0.1, $"{now.Io / 1048576.0:0.0} MB/s, Windows {disk / 1048576.0:0.0} MB/s");
				n.Check("as Windows: processes", Math.Abs(now.Processes - own2.Value(count)) <= 4.0, $"{now.Processes}, Windows {own2.Value(count):0}");
			}

			// 256 MB
			long before = Me().Row.Private;
			byte[] much = GC.AllocateUninitializedArray<byte>(256 << 20, true);
			for (int i = 0; i < much.Length; i += 4096)
			{
				much[i] = 1;
			}
			Look();
			long more = Me().Row.Private - before;
			n.Check("memory", Math.Abs(more / 1048576.0 - 256.0) < 24.0, $"{more / 1048576.0:0} MB more for 256 MB");
			GC.KeepAlive(much);
			much = null!;

			// 200 MB written and read
			Look();
			Thread.Sleep(300);
			Look();
			sw.Restart();
			byte[] part = new byte[1 << 20];
			Random.Shared.NextBytes(part);
			using (FileStream f = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.WriteThrough))
			{
				for (int i = 0; i < 150; i++)
				{
					f.Write(part);
				}
				f.Position = 0;
				for (int i = 0; i < 50; i++)
				{
					f.ReadExactly(part);
				}
			}
			while (sw.ElapsedMilliseconds < 1000)
			{
				Thread.Sleep(10);
			}
			Look();
			double moved = Me().Io * sw.Elapsed.TotalSeconds / 1048576.0;
			n.Check("read and written", Math.Abs(moved - 200.0) < 15.0, $"{moved:0} MB for 200 MB");

			// 40 MB over the network card's stack (to ourselves)
			TcpListener ear = new TcpListener(IPAddress.Loopback, 0);
			ear.Start();
			Look();
			Thread.Sleep(1200);
			Look();
			sw.Restart();
			Task sink = Task.Run(delegate
			{
				using TcpClient c = ear.AcceptTcpClient();
				byte[] b = new byte[1 << 20];
				while (c.GetStream().Read(b) > 0) { }
			});
			using (TcpClient c = new TcpClient())
			{
				c.Connect(IPAddress.Loopback, ((IPEndPoint)ear.LocalEndpoint).Port);
				for (int i = 0; i < 40; i++)
				{
					c.GetStream().Write(part);
				}
			}
			sink.Wait(5000);
			ear.Stop();
			Thread.Sleep(2500);   // Windows hands the counts over a little later
			Look();
			double net = Me().Net * sw.Elapsed.TotalSeconds / 1048576.0;
			n.Say($"INFO network of a program: {net:0} MB for 40 MB sent and 40 received on this PC itself");
			n.Say($"INFO speed {pc.Mhz:0} of {pc.BaseMhz} MHz; disks {string.Join(", ", pc.Disks.Select(d => d.Number + " " + (d.Busy * 100.0).ToString("0") + " %"))}");
		}
		finally
		{
			try { File.Delete(file); } catch { }
		}
		n.Say(n.Bad == 0 ? "ALL PASS" : n.Bad + " FAILED");
		return n.Bad == 0 ? 0 : 1;
	}
}
