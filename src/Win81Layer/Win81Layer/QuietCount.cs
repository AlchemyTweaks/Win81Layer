#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Windows.Threading;

namespace Win81Layer;

// For the tests: how much a window goes on doing when nobody touches it. What is counted are the pieces of work its thread is
// given; something that never ends gives it thousands in a second.
internal static class QuietCount
{
	private static readonly PropertyInfo? NameOf = typeof(DispatcherOperation).GetProperty("Name", BindingFlags.Instance | BindingFlags.NonPublic);

	// After "settle" ms, for "watch" ms: the number of pieces a second, and the three most frequent.
	internal static (double PerSecond, string What) During(int settle, int watch)
	{
		Rest(settle);
		Dictionary<string, int> seen = new Dictionary<string, int>();
		void Posted(object sender, DispatcherHookEventArgs e)
		{
			string n = NameOf?.GetValue(e.Operation) as string ?? "?";
			seen[n] = seen.TryGetValue(n, out int c) ? c + 1 : 1;
		}
		DispatcherHooks hooks = Dispatcher.CurrentDispatcher.Hooks;
		hooks.OperationPosted += Posted;
		Stopwatch sw = Stopwatch.StartNew();
		try
		{
			Rest(watch);
		}
		finally
		{
			hooks.OperationPosted -= Posted;
		}
		double s = sw.Elapsed.TotalSeconds;
		return (seen.Values.Sum() / s, string.Join(", ", seen.OrderByDescending(p => p.Value).Take(3).Select(p => $"{p.Value / s:0}x {p.Key}")));
	}

	private static void Rest(int ms)
	{
		DispatcherFrame f = new DispatcherFrame();
		DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(ms) };
		t.Tick += delegate { f.Continue = false; };
		t.Start();
		Dispatcher.PushFrame(f);
		t.Stop();
	}
}
