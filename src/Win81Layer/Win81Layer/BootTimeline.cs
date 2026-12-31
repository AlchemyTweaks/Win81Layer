#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Win81Layer;

// Where this process's start went, so a real reboot explains itself. Mark stamps one line (time since the process was
// created, process CPU, methods JIT compiled, assemblies loaded, thread) into a fixed table: any thread, no allocation, no
// file, no Logger and no SettingsStore, so Program.Main can call it first thing and a diagnostics mode is not disturbed.
// Flush turns what is new into one Logger.Log block; the logger never blocks the caller. The shell flushes 1 s after the
// boot cover's ready signal, and once more at +120 s with the CPU of every thread by name (the shell's first two minutes
// of CPU are mostly on threads that have already exited, which nothing else can name), and writes that thread list again at
// +10 min: delayed tier-up comes after +120 s, so that block alone looks better than the steady state. The supervisor flushes
// when its shell is healthy. After the last flush Mark is one volatile read, so the later rebuilds of a bar cost nothing.
internal static class BootTimeline
{
	private const int Capacity = 128;

	private struct Entry
	{
		public string? Name;

		public long A;

		public long B;

		public long WallMs;

		public long CpuMs;

		public int Jit;

		public int JitMs;

		public int Assemblies;

		public int ThreadId;
	}

	private static readonly Entry[] Entries = new Entry[Capacity];

	private static readonly long CreationFileTime;

	private static readonly object FlushGate = new object();

	private static int _next;

	private static int _written;

	private static int _assemblies;

	private static volatile bool _closed;

	private static string _role = "process";

	// Only --bootcovertest sets it: the block goes there instead of the logger, which is silent in a diagnostics mode.
	internal static Action<string>? TestSink;

	static BootTimeline()
	{
		try
		{
			GetProcessTimes(GetCurrentProcess(), out CreationFileTime, out _, out _, out _);
			_assemblies = AppDomain.CurrentDomain.GetAssemblies().Length;
			AppDomain.CurrentDomain.AssemblyLoad += delegate
			{
				Interlocked.Increment(ref _assemblies);
			};
		}
		catch
		{
		}
	}

	// Real time since the process was created. Unlike Environment.TickCount64 this does not start with the runtime.
	internal static long UptimeMs
	{
		get
		{
			GetSystemTimePreciseAsFileTime(out long now);
			return (now - CreationFileTime) / 10000L;
		}
	}

	// a and b: optional numbers for the line (a time in ms, a count). Negative means none.
	internal static void Mark(string name, long a = -1L, long b = -1L)
	{
		if (_closed)
		{
			return;
		}
		int i = Interlocked.Increment(ref _next) - 1;
		if (i >= Capacity)
		{
			return;
		}
		try
		{
			GetProcessTimes(GetCurrentProcess(), out long created, out _, out long kernel, out long user);
			GetSystemTimePreciseAsFileTime(out long now);
			ref Entry e = ref Entries[i];
			e.WallMs = (now - created) / 10000L;
			e.CpuMs = (kernel + user) / 10000L;
			e.Jit = (int)System.Runtime.JitInfo.GetCompiledMethodCount(false);
			e.JitMs = (int)System.Runtime.JitInfo.GetCompilationTime(false).TotalMilliseconds;
			e.Assemblies = Volatile.Read(ref _assemblies);
			e.ThreadId = Environment.CurrentManagedThreadId;
			e.A = a;
			e.B = b;
			Volatile.Write(ref e.Name, name);   // written last: a flush on another thread skips a line still being filled
		}
		catch
		{
		}
	}

	internal static void SetRole(string role)
	{
		_role = role;
	}

	// One block with the marks not yet written. Never throws. why says which flush this is.
	internal static void Flush(string why)
	{
		try
		{
			string? block;
			lock (FlushGate)
			{
				block = BuildBlock(why);
			}
			if (block != null)
			{
				Write(block);
			}
		}
		catch
		{
		}
	}

	// The last flush of this process's start. Later marks are dropped at their first line.
	internal static void Close(string why)
	{
		Flush(why);
		_closed = true;
	}

	private const long SteadyBlockMs = 600000L;

	// The shell: 1 s after the ready signal the block, at +120 s the block with the threads' CPU, at +10 min the threads again.
	// Once.
	private static int _scheduled;

	internal static void ScheduleShellFlushes()
	{
		if (Interlocked.Exchange(ref _scheduled, 1) != 0)
		{
			return;
		}
		Task.Run(async delegate
		{
			try
			{
				await Task.Delay(1000);
				Flush("ready + 1 s");
				long left = 120000L - UptimeMs;
				if (left > 0L)
				{
					await Task.Delay(TimeSpan.FromMilliseconds(left));
				}
				Close("+120 s");
				LastStart.Note();
				Write(ThreadCpuBlock());
				await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0L, SteadyBlockMs - UptimeMs)));
				Write(ThreadCpuBlock());
			}
			catch
			{
			}
		});
	}

	private static string? BuildBlock(string why)
	{
		int end = Math.Min(Volatile.Read(ref _next), Capacity);
		if (_written >= end)
		{
			return null;
		}
		StringBuilder sb = new StringBuilder(4096);
		DateTime created = DateTime.FromFileTime(CreationFileTime);
		sb.Append("[boot-timeline] ").Append(_role).Append(" pid ").Append(Environment.ProcessId.ToString(CultureInfo.InvariantCulture))
			.Append(", created ").Append(created.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture))
			.Append(", ").Append(why).Append(Environment.NewLine);
		sb.Append("     +ms     cpu     jit   jitms asm tid  mark").Append(Environment.NewLine);
		int i = _written;
		for (; i < end; i++)
		{
			if (Volatile.Read(ref Entries[i].Name) == null)
			{
				break;   // still being filled by its thread: the next flush takes it
			}
			Entry e = Entries[i];
			sb.Append(e.WallMs.ToString(CultureInfo.InvariantCulture).PadLeft(8))
				.Append(e.CpuMs.ToString(CultureInfo.InvariantCulture).PadLeft(8))
				.Append(e.Jit.ToString(CultureInfo.InvariantCulture).PadLeft(8))
				.Append(e.JitMs.ToString(CultureInfo.InvariantCulture).PadLeft(8))
				.Append(e.Assemblies.ToString(CultureInfo.InvariantCulture).PadLeft(4))
				.Append(e.ThreadId.ToString(CultureInfo.InvariantCulture).PadLeft(4))
				.Append("  ").Append(e.Name);
			if (e.A >= 0L)
			{
				sb.Append(' ').Append(e.A.ToString(CultureInfo.InvariantCulture));
			}
			if (e.B >= 0L)
			{
				sb.Append(' ').Append(e.B.ToString(CultureInfo.InvariantCulture));
			}
			sb.Append(Environment.NewLine);
		}
		_written = i;
		return sb.ToString();
	}

	private static void Write(string block)
	{
		Action<string>? sink = TestSink;
		if (sink != null)
		{
			sink(block);
			return;
		}
		Logger.Log(block.TrimEnd());
	}

	// CPU of every live thread by name, and what the threads that have already exited used (total minus live).
	[MethodImpl(MethodImplOptions.NoInlining)]
	internal static string ThreadCpuBlock()
	{
		StringBuilder sb = new StringBuilder(2048);
		GetProcessTimes(GetCurrentProcess(), out _, out _, out long kernel, out long user);
		long totalMs = (kernel + user) / 10000L;
		List<(long Ms, string Line)> lines = new List<(long, string)>();
		long liveMs = 0L;
		long privateMb;
		using (Process self = Process.GetCurrentProcess())
		{
			privateMb = self.PrivateMemorySize64 / 1048576L;
			foreach (ProcessThread t in self.Threads)
			{
				using (t)
				{
					nint h = OpenThread(0x0800u /*THREAD_QUERY_LIMITED_INFORMATION*/, false, (uint)t.Id);
					if (h == IntPtr.Zero)
					{
						continue;
					}
					try
					{
						if (!GetThreadTimes(h, out _, out _, out long k, out long u))
						{
							continue;
						}
						long ms = (k + u) / 10000L;
						liveMs += ms;
						string name = "";
						if (GetThreadDescription(h, out nint text) >= 0 && text != IntPtr.Zero)
						{
							name = Marshal.PtrToStringUni(text) ?? "";
							LocalFree(text);
						}
						lines.Add((ms, FormattableString.Invariant($"{ms,8} ms user {u / 10000L,6}  {(name.Length > 0 ? name : "tid " + t.Id)}")));
					}
					finally
					{
						CloseHandle(h);
					}
				}
			}
		}
		lines.Sort((a, b) => b.Ms.CompareTo(a.Ms));
		sb.Append("[boot-timeline] ").Append(_role).Append(FormattableString.Invariant($" CPU at +{UptimeMs / 1000L} s: total {totalMs} ms, {lines.Count} live threads {liveMs} ms, exited threads {Math.Max(0L, totalMs - liveMs)} ms, private {privateMb} MB, methods JIT compiled {System.Runtime.JitInfo.GetCompiledMethodCount(false)}")).Append(Environment.NewLine);
		foreach ((long _, string line) in lines)
		{
			sb.Append(line).Append(Environment.NewLine);
		}
		return sb.ToString();
	}

	// QA only: an empty table, as at process start.
	internal static void QaReset()
	{
		lock (FlushGate)
		{
			Array.Clear(Entries);
			_next = 0;
			_written = 0;
			_closed = false;
		}
	}

	[DllImport("kernel32.dll")]
	private static extern nint GetCurrentProcess();

	[DllImport("kernel32.dll")]
	private static extern bool GetProcessTimes(nint process, out long creation, out long exit, out long kernel, out long user);

	[DllImport("kernel32.dll")]
	private static extern void GetSystemTimePreciseAsFileTime(out long fileTime);

	[DllImport("kernel32.dll")]
	private static extern nint OpenThread(uint access, bool inherit, uint id);

	[DllImport("kernel32.dll")]
	private static extern bool GetThreadTimes(nint thread, out long creation, out long exit, out long kernel, out long user);

	[DllImport("kernel32.dll")]
	private static extern int GetThreadDescription(nint thread, out nint description);

	[DllImport("kernel32.dll")]
	private static extern nint LocalFree(nint memory);

	[DllImport("kernel32.dll")]
	private static extern bool CloseHandle(nint handle);
}
