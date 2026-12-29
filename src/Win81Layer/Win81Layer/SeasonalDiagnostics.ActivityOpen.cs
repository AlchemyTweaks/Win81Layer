#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Win81Layer;

// --activitytest <dir> open: where the time of an opening of the task manager goes, stage by stage, until its list is on the screen
internal static partial class SeasonalDiagnostics
{
	// Tells when the first drawing that has rows of the list in it is done.
	private static void OnceListed(Window w, Action full)
	{
		bool had = false;
		void Each(object? s, EventArgs e)
		{
			if (!had && Under<ListBoxItem>(w).Any(i => i.ActualHeight > 0.0))
			{
				had = true;
				System.Windows.Media.CompositionTarget.Rendering -= Each;
				w.Dispatcher.BeginInvoke(DispatcherPriority.Input, full);   // (Rendering is told before the drawing)
			}
		}
		System.Windows.Media.CompositionTarget.Rendering += Each;
	}

	private static IEnumerable<T> Under<T>(DependencyObject top) where T : DependencyObject
	{
		for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(top); i++)
		{
			DependencyObject c = System.Windows.Media.VisualTreeHelper.GetChild(top, i);
			if (c is T t)
			{
				yield return t;
			}
			foreach (T more in Under<T>(c))
			{
				yield return more;
			}
		}
	}

	private static int RunActivityOpen(string outDir, bool rehearsed)
	{
		Notes n = new Notes(Path.Combine(outDir, "activity-open.txt"));
		SettingsStore.DiagnosticsOverride = SettingsStore.Load();
		SettingsStore.DiagnosticsOverride.ActivityKept = "";
		App.ApplyProcessRenderMode(new AppSettings { ProcessSoftwareRender = true });   // as the shell draws
		WindowGlass.Qa = Environment.GetCommandLineArgs().Contains("--glass");
		Rect work = SystemParameters.WorkArea;
		Window plain = new Window { Width = 300.0, Height = 200.0, Left = work.Right - 320.0, Top = work.Bottom - 220.0, WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false, Content = new ScrollViewer { Content = new TextBlock { Text = "test", FontFamily = ActivityWindow.Ui } } };
		List<double[]> all = new List<double[]>();
		string[] stages = { "frame", "rail", "page", "made", "handle", "loaded", "ask", "came", "shown", "drawn", "read", "filled", "full" };
		try
		{
			plain.Show();
			Until(() => false, 1500);
			if (rehearsed)
			{
				Held was = Holds();
				long r0 = Stopwatch.GetTimestamp();
				ActivityWindow.Rehearse();
				double took = Stopwatch.GetElapsedTime(r0).TotalMilliseconds;
				Until(() => false, 1000);
				System.Threading.Tasks.Task back = AfterWindow.GiveBack(test: true);
				Until(() => back.IsCompleted, 5000);
				n.Say($"rehearsed in {took:0} ms, private {was.Private:0.0} -> {Holds().Private:0.0} MB");
			}
			n.Say("ms from the start of the opening   " + string.Join("  ", stages.Select(s => s.PadLeft(6))));
			for (int round = 1; round <= 13; round++)
			{
				Dictionary<string, double> at = new Dictionary<string, double>();
				long t0 = Stopwatch.GetTimestamp();
				void Mark(string s) { lock (at) { at.TryAdd(s, Stopwatch.GetElapsedTime(t0).TotalMilliseconds); } }
				ActivityWindow.QaMark = delegate(string s)
				{
					Mark(s);
				};
				ActivityWindow w = new ActivityWindow("Programs") { WindowStartupLocation = WindowStartupLocation.Manual, Width = 1040.0, Height = 700.0, Left = work.Right - 1050.0, Top = work.Bottom - 710.0, ShowActivated = false, ShowInTaskbar = false };
				Mark("made");
				w.ContentRendered += delegate { Mark("drawn"); };
				OnceListed(w, delegate { Mark("full"); });
				w.Ahead();
				((Window)w).Show();
				Mark("shown");
				Until(() => at.ContainsKey("full"), 5000);
				Until(() => false, 300);
				w.Close();
				double[] row = stages.Select(s => at.GetValueOrDefault(s, double.NaN)).ToArray();
				if (round == 5)
				{
					// a window with nothing in it, for comparison: what Windows and WPF take on their own
					long e0 = Stopwatch.GetTimestamp();
					Window empty = new Window { WindowStyle = WindowStyle.None, WindowStartupLocation = WindowStartupLocation.Manual, Width = 1040.0, Height = 700.0, Left = work.Right - 1050.0, Top = work.Bottom - 710.0, ShowActivated = false, ShowInTaskbar = false, Background = System.Windows.Media.Brushes.Black };
					bool drawn = false;
					double shown = 0.0, all0 = 0.0;
					empty.ContentRendered += delegate { all0 = Stopwatch.GetElapsedTime(e0).TotalMilliseconds; drawn = true; };
					empty.Show();
					shown = Stopwatch.GetElapsedTime(e0).TotalMilliseconds;
					Until(() => drawn, 3000);
					n.Say($"an empty window: shown {shown:0.0}, drawn {all0:0.0}");
					empty.Close();
				}
				all.Add(row);
				n.Say($"opening {round}{(round > 9 ? ", heaps only" : round > 5 ? ", after giving back" : "")}".PadRight(35) + string.Join("  ", row.Select(v => v.ToString("0.0").PadLeft(6))));
				Until(() => false, 300);
				if (round >= 5)
				{
					System.Threading.Tasks.Task back = AfterWindow.GiveBack(test: true, pages: round < 9);   // as after each closing in the shell
					Until(() => back.IsCompleted, 5000);
				}
			}
			foreach ((string what, IEnumerable<double[]> set) in new[] { ("middle, warm", all.Skip(1).Take(4)), ("middle, after giving back", all.Skip(5).Take(4)), ("middle, heaps only", all.Skip(9)) })
			{
				n.Say(what.PadRight(35) + string.Join("  ", stages.Select((_, i) => set.Select(r => r[i]).OrderBy(v => v).ElementAt(1).ToString("0.0").PadLeft(6))));
			}
		}
		finally
		{
			ActivityWindow.QaMark = null;
			plain.Close();
			SettingsStore.DiagnosticsOverride = null;
		}
		return 0;
	}
}
