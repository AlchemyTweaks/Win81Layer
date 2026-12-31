#nullable enable

using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;

namespace Win81Layer;

// Whether a window of files answers. While it is in front it is asked five times a second, and when the answer took longer than a
// tenth of a second the log says for how long and what it was doing: the kind of view and the kind of work, no names and no places.
internal sealed class FilesPulse : IDisposable
{
	private const int EveryMs = 200;

	private const double SlowMs = 100.0;

	private const int Most = 40;   // lines for one window

	private readonly Dispatcher _ui;

	private readonly Func<string> _where;

	private readonly Timer _timer;

	private long _asked;           // when; 0: nothing is on its way

	private long _began;

	private double _longest;

	private string _work = "";

	private int _told;

	private bool _on, _over;

	private static readonly System.Reflection.FieldInfo? Method = typeof(DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

	internal FilesPulse(Dispatcher ui, Func<string> where)
	{
		(_ui, _where) = (ui, where);
		_timer = new Timer(Ask);
	}

	// UI thread, as everything but Ask
	internal void Run(bool on)
	{
		if (_on == on || _over)
		{
			return;
		}
		_on = on;
		if (on)
		{
			_ui.Hooks.OperationStarted += Started;
			_ui.Hooks.OperationCompleted += Completed;
			_timer.Change(EveryMs, EveryMs);
		}
		else
		{
			_timer.Change(Timeout.Infinite, Timeout.Infinite);
			_ui.Hooks.OperationStarted -= Started;
			_ui.Hooks.OperationCompleted -= Completed;
		}
	}

	private void Ask(object? _)
	{
		if (Interlocked.CompareExchange(ref _asked, Stopwatch.GetTimestamp(), 0L) == 0L)
		{
			_ui.BeginInvoke(DispatcherPriority.Input, (Action)Answer);
		}
	}

	private void Answer()
	{
		double ms = Stopwatch.GetElapsedTime(Interlocked.Exchange(ref _asked, 0L)).TotalMilliseconds;
		if (ms > SlowMs && ms < 60000.0 && _on && _told < Most)
		{
			_told++;
			Logger.Log($"Files: no answer for {ms:0} ms; {_where()}; longest work {_longest:0} ms{(_work.Length > 0 ? ": " + _work : "")}");
		}
		(_longest, _work) = (0.0, "");
	}

	private void Started(object _, DispatcherHookEventArgs e) => _began = Stopwatch.GetTimestamp();

	private void Completed(object _, DispatcherHookEventArgs e)
	{
		double ms = Stopwatch.GetElapsedTime(_began).TotalMilliseconds;
		if (ms > 20.0 && ms > _longest)
		{
			_longest = ms;
			_work = Method?.GetValue(e.Operation) is Delegate d ? d.Method.DeclaringType?.Name + "." + d.Method.Name : "";
		}
	}

	public void Dispose()
	{
		Run(false);
		_over = true;
		_timer.Dispose();
	}
}
