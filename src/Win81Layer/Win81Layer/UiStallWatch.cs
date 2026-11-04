#nullable enable

using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace Win81Layer;

// Says when the UI thread stopped and what it was doing, always on: a 34 s hang on 2026-11-04 left no trace of its cause.
// The shell clock's tick stamps a time (one kernel call, one volatile write) and a background thread looks at it every 2 s or
// at the clock's own interval when that is longer, so it never wakes more often than the clock does, touching no file. Silence
// past the clock's interval + 2 s logs one line, and the next tick logs how long it lasted. The time is unbiased: sleep and
// hibernate do not count. Named places in the shell write a mark (one volatile write) and a dispatcher hook keeps the last
// operation; only a stall report reads its name.
internal static class UiStallWatch
{
	internal const long GraceMs = 2000L;

	private const int PollMs = 2000;

	private static long _lastTickMs;

	private static int _intervalMs = 1000;

	private static volatile string? _mark;

	private static volatile DispatcherOperation? _lastOp;

	private static volatile bool _inStall;

	private static long _stallStartMs;

	private static string _stallCause = "";

	private static Thread? _thread;

	private static Dispatcher? _hooked;

	private static readonly PropertyInfo? OpName = typeof(DispatcherOperation).GetProperty("Name", BindingFlags.Instance | BindingFlags.NonPublic);

	// Only --bootcovertest sets these: where the two lines go (the logger is silent there) and a quicker look.
	internal static Action<string>? TestSink;

	internal static int TestPollMs;

	// Pure: is this silence a stall? The test drives it with a fake clock.
	internal static bool IsStall(long silenceMs, int intervalMs)
	{
		return silenceMs > intervalMs + GraceMs;
	}

	// Pure: how long the watch sleeps at this clock interval.
	internal static int PollMsFor(int intervalMs)
	{
		return Math.Max(PollMs, intervalMs);
	}

	internal static int QaIntervalMs => Volatile.Read(ref _intervalMs);

	internal static long NowMs()
	{
		QueryUnbiasedInterruptTime(out long hundredNs);
		return hundredNs / 10000L;
	}

	// First line of the shell clock's tick (UI thread).
	internal static void NoteTick(int intervalMs)
	{
		Volatile.Write(ref _intervalMs, intervalMs);
		long now = NowMs();
		Volatile.Write(ref _lastTickMs, now);
		if (_inStall)
		{
			_inStall = false;
			Report(FormattableString.Invariant($"[stall] over after {(now - Volatile.Read(ref _stallStartMs)) / 1000.0:0.0} s, last op {_stallCause}"));
		}
	}

	// The clock's mode changed on this tick: the next tick is judged by the new interval, not the one this tick came on.
	internal static void NoteInterval(int intervalMs)
	{
		Volatile.Write(ref _intervalMs, intervalMs);
	}

	// What the UI thread is about to do (any named place that can take long). One volatile write.
	internal static void Mark(string op)
	{
		_mark = op;
	}

	// Once, on the UI thread, when the shell clock starts.
	internal static void Start(Dispatcher dispatcher)
	{
		if (_thread != null)
		{
			return;
		}
		Volatile.Write(ref _lastTickMs, NowMs());
		try
		{
			dispatcher.Hooks.OperationStarted += OnOperationStarted;
			_hooked = dispatcher;
		}
		catch (Exception ex)
		{
			Report("[stall] no dispatcher hook, named marks only: " + ex.Message);
		}
		_thread = new Thread(WatchLoop)
		{
			IsBackground = true,
			Name = "UiStallWatch",
			Priority = ThreadPriority.AboveNormal   // a loaded machine is when this has to say something
		};
		_thread.Start();
	}

	// QA only: the watch off again, so a test can start it over.
	internal static void QaStop()
	{
		Thread? t = _thread;
		_thread = null;
		t?.Join(5000);
		if (_hooked != null)
		{
			_hooked.Hooks.OperationStarted -= OnOperationStarted;
			_hooked = null;
		}
		_inStall = false;
	}

	private static void OnOperationStarted(object? sender, DispatcherHookEventArgs e)
	{
		_lastOp = e.Operation;
	}

	private static void WatchLoop()
	{
		Thread self = Thread.CurrentThread;
		while (ReferenceEquals(_thread, self))
		{
			Thread.Sleep(TestPollMs > 0 ? TestPollMs : PollMsFor(Volatile.Read(ref _intervalMs)));
			try
			{
				if (_inStall)
				{
					continue;
				}
				long last = Volatile.Read(ref _lastTickMs);
				long silence = NowMs() - last;
				if (!IsStall(silence, Volatile.Read(ref _intervalMs)))
				{
					continue;
				}
				Volatile.Write(ref _stallStartMs, last);
				_stallCause = Describe();
				_inStall = true;
				string since = DateTime.Now.AddMilliseconds(-silence).ToString("HH:mm:ss.f", CultureInfo.InvariantCulture);
				Report("[stall] UI thread silent since " + since + ", last op " + _stallCause);
			}
			catch
			{
			}
		}
	}

	// The last named mark and the operation running now. DispatcherOperation.Name is internal; read here only.
	private static string Describe()
	{
		string? name = null;
		try
		{
			DispatcherOperation? op = _lastOp;
			if (op != null && OpName != null)
			{
				name = OpName.GetValue(op) as string;
			}
		}
		catch
		{
		}
		return (_mark ?? "(no mark)") + " / " + (name ?? "(no operation)");
	}

	private static void Report(string line)
	{
		Action<string>? sink = TestSink;
		if (sink != null)
		{
			sink(line);
			return;
		}
		Logger.Log(line);
	}

	[DllImport("kernel32.dll")]
	private static extern bool QueryUnbiasedInterruptTime(out long hundredNs);
}
