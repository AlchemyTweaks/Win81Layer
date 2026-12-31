#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace Win81Layer;

// --leansupervisortest <outDir>
//
// Proves the supervisor's lean start without being a supervisor: it takes the same route out of Program.Main (no
// App.InitializeComponent, so no BAML) and does what the supervisor process does on its UI thread, the end-session guard and
// a dispatcher that keeps pumping. It never starts RunSupervisor, never touches the supervisor or single-instance mutex and
// never launches anything: a real --supervisor would start a second real shell. Read-only (App sets it first), the only
// files it writes are in outDir. Reports the assemblies and the private bytes, the two numbers the split is meant to lower.
// Exits by itself: 0 pass, 1 fail, 2 bad arguments, 3 deadline.
internal static class LeanSupervisorDiagnostics
{
	private const int HardDeadlineMs = 30000;

	private const int PumpMs = 2000;

	private static readonly List<(string Name, bool Pass, string Detail)> Checks = new List<(string, bool, string)>();

	private static int _loadedByEarlyStart;

	private static string _earlyNames = "";

	// The supervisor's first act for real, with a harmless program in the shell's place: a command prompt that ends at once
	// with a known code. "old" as the third argument takes the launcher used before, to compare the two.
	internal static void RehearseEarlyStart(string[] args)
	{
		string before = AssemblyNames();
		string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
		if (Array.IndexOf(args, "old") >= 0)
		{
			OldLaunch(cmd);
			return;
		}
		bool started = EarlyShell.Launch(cmd, "/c exit 7");
		string after = AssemblyNames();
		_loadedByEarlyStart = after.Split('\n').Length - before.Split('\n').Length;
		_earlyNames = after.Replace('\n', ' ');
		uint code = 0u;
		bool ended = started && WaitForSingleObject(EarlyShell.Handle, 5000u) == 0u && GetExitCodeProcess(EarlyShell.Handle, out code);
		Check("early-start-runs-a-program", ended && code == 7u, started ? "exit code " + code : EarlyShell.Note ?? "");
		Check("early-start-loads-no-wpf", !after.Contains("Presentation") && !after.Contains("WindowsBase"), $"{_loadedByEarlyStart} more assemblies: {_earlyNames}");
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	private static void OldLaunch(string cmd)
	{
		App.RehearseOldStart(cmd);
	}

	[DllImport("kernel32.dll")]
	private static extern uint WaitForSingleObject(nint handle, uint ms);

	[DllImport("kernel32.dll")]
	private static extern bool GetExitCodeProcess(nint handle, out uint code);

	private static void Check(string name, bool pass, string detail = "")
	{
		Checks.Add((name, pass, detail));
	}

	internal static void Begin(App app, string[] args)
	{
		int i = Array.IndexOf(args, "--leansupervisortest");
		string? dir = i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : null;
		if (string.IsNullOrEmpty(dir))
		{
			Environment.Exit(2);
			return;
		}
		Thread deadline = new Thread(delegate ()
		{
			Thread.Sleep(HardDeadlineMs);
			Environment.Exit(3);
		})
		{
			IsBackground = true,
			Name = "LeanSupervisorTest.Deadline"
		};
		deadline.Start();
		Directory.CreateDirectory(dir);
		string assembliesAtBegin = AssemblyNames();
		ResourceDictionary resources = app.Resources;
		Check("no-application-resources", resources.MergedDictionaries.Count == 0 && resources.Count == 0, $"merged={resources.MergedDictionaries.Count} keys={resources.Count}");
		bool guard = app.PrepareSupervisorProcess(out string guardDetail);
		Check("end-session-guard", guard, guardDetail);
		Check("shutdown-mode", app.ShutdownMode == ShutdownMode.OnExplicitShutdown, app.ShutdownMode.ToString());
		GuardChecks(dir);
		int ticks = 0;
		DispatcherTimer pump = new DispatcherTimer(DispatcherPriority.Background)
		{
			Interval = TimeSpan.FromMilliseconds(100L)
		};
		pump.Tick += delegate
		{
			ticks++;
		};
		pump.Start();
		DispatcherTimer end = new DispatcherTimer(DispatcherPriority.Normal)
		{
			Interval = TimeSpan.FromMilliseconds(PumpMs)
		};
		end.Tick += delegate
		{
			end.Stop();
			pump.Stop();
			Check("dispatcher-pumps", ticks >= 10, $"{ticks} ticks in {PumpMs} ms");
			Finish(app, dir, assembliesAtBegin);
		};
		end.Start();
	}

	// The hand-over to the small guard, with a harmless program in the launcher's place and names of its own. The guard runs from
	// a copy in the test's folder, where nothing lies that it could start.
	private static void GuardChecks(string dir)
	{
		Check("guard-when", SmallGuard.Due(7, SmallGuard.SteadyMs, false, 0, 0L) && !SmallGuard.Due(0, SmallGuard.SteadyMs, false, 0, 0L) && !SmallGuard.Due(7, SmallGuard.SteadyMs - 1L, false, 0, 0L)
			&& !SmallGuard.Due(7, SmallGuard.SteadyMs, true, 0, 0L) && !SmallGuard.Due(7, SmallGuard.SteadyMs, false, 1, SmallGuard.TryAgainMs - 1L) && SmallGuard.Due(7, SmallGuard.SteadyMs, false, 2, SmallGuard.TryAgainMs)
			&& !SmallGuard.Due(7, SmallGuard.SteadyMs, false, SmallGuard.Tries, long.MaxValue), "stable for 2 minutes, not while the session ends, three tries");
		SmallGuard.Seen? ended = SmallGuard.AfterWatch(new[] { "--supervisor", SmallGuard.Switch, "5440", "4294967295", "134431490596279315", "134431490843450299" });
		SmallGuard.Seen? hung = SmallGuard.AfterWatch(new[] { "--supervisor", SmallGuard.Switch, "5", "259", "134431490596279315", "134431490843450299" });
		Check("guard-note", ended is { Pid: 5440, ExitCode: uint.MaxValue, Hung: false } && Math.Abs((ended.Ended - ended.Started).TotalSeconds - 24.717) < 0.01 && hung is { Hung: true }
			&& SmallGuard.AfterWatch(new[] { "--supervisor" }) == null && SmallGuard.AfterWatch(new[] { SmallGuard.Switch, "x", "1", "1", "1" }) == null && SmallGuard.AfterWatch(new[] { SmallGuard.Switch, "1", "1", "1" }) == null, ended?.ToString() ?? "");
		HangDump.Monitor m = new HangDump.Monitor();
		m.Expect(100L, 5, 50000L);
		HangDump.Monitor moved = new HangDump.Monitor();
		moved.Expect(100L, 5, 50000L);
		Check("guard-hang-dump", m.Sample(100L, 5, 50000L, hold: false) && !m.Sample(100L, 5, 70000L, hold: false) && !moved.Sample(101L, 5, 50000L, hold: false), "a beat that still stands is dumped at the first look, one that moves is not");
		string? exe = null;
		for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null && exe == null; d = d.Parent)
		{
			foreach (string at in new[] { Path.Combine(d.FullName, SmallGuard.FileName), Path.Combine(d.FullName, "Win81Watch", "bin", SmallGuard.FileName) })
			{
				exe ??= File.Exists(at) ? at : null;
			}
		}
		Check("guard-missing-stays", !SmallGuard.Start(dir, Environment.ProcessId, "none", "x", out string none, out _), none);
		if (exe == null)
		{
			Check("guard-file", false, SmallGuard.FileName + " was not found");
			return;
		}
		string home = Path.Combine(dir, "guard");
		Directory.CreateDirectory(home);
		File.Copy(exe, Path.Combine(home, SmallGuard.FileName), overwrite: true);
		string name = "t" + Environment.ProcessId;
		using System.Diagnostics.Process? stand = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "PING.EXE"), "-n 25 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true });
		if (stand == null)
		{
			Check("guard-starts", false, "no program to guard");
			return;
		}
		int pid = 0;
		try
		{
			using System.IO.MemoryMappedFiles.MemoryMappedFile map = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew("Local\\Win81Layer.Heartbeat." + name, 4096);
			using System.IO.MemoryMappedFiles.MemoryMappedViewAccessor v = map.CreateViewAccessor(0, 32);
			v.Write(0, 0x57384248u);
			v.Write(4, 1);
			v.Write(8, stand.Id);
			v.Write(16, DateTime.UtcNow.Ticks);
			System.Diagnostics.Stopwatch t = System.Diagnostics.Stopwatch.StartNew();
			bool on = SmallGuard.Start(home, stand.Id, name, Path.Combine(home, "none.marker"), out string how, out pid);
			long ms = t.ElapsedMilliseconds;
			bool second = SmallGuard.Start(home, stand.Id, name, "x", out string again, out int other);
			Check("guard-starts", on && pid > 0 && second && other == 0, $"{how} in {ms} ms; a second one: {again}");
			Check("guard-other-launcher", !SmallGuard.Start(home, stand.Id, name + "x", "x", out string wrong, out _), wrong);
		}
		finally
		{
			foreach (int p in new[] { pid, stand.Id })
			{
				try
				{
					using System.Diagnostics.Process? q = p > 0 ? System.Diagnostics.Process.GetProcessById(p) : null;
					q?.Kill();
				}
				catch (ArgumentException)
				{
				}
			}
		}
	}

	private static void Finish(App app, string dir, string assembliesAtBegin)
	{
		string assemblies = AssemblyNames();
		Check("no-winforms", Array.IndexOf(assemblies.Split('\n'), "System.Windows.Forms") < 0);
		long privateBytes = 0L;
		long workingSet = 0L;
		PROCESS_MEMORY_COUNTERS_EX counters = new PROCESS_MEMORY_COUNTERS_EX { cb = (uint)Marshal.SizeOf<PROCESS_MEMORY_COUNTERS_EX>() };
		if (K32GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.cb))
		{
			privateBytes = (long)counters.PrivateUsage;
			workingSet = (long)counters.WorkingSetSize;
		}
		int assemblyCount = AppDomain.CurrentDomain.GetAssemblies().Length;
		long jit = System.Runtime.JitInfo.GetCompiledMethodCount(false);
		long uptime = BootTimeline.UptimeMs;
		StringBuilder timeline = new StringBuilder();
		BootTimeline.TestSink = (string block) => timeline.Append(block);
		BootTimeline.Mark("lean test end");
		BootTimeline.Flush("lean test");
		int pass = 0;
		int fail = 0;
		StringBuilder report = new StringBuilder();
		foreach ((string name, bool ok, string detail) in Checks)
		{
			if (ok)
			{
				pass++;
			}
			else
			{
				fail++;
			}
			report.Append(ok ? "PASS " : "FAIL ").Append(name).Append("  ").Append(detail).Append("\r\n");
		}
		report.Insert(0, FormattableString.Invariant($"pass={pass} fail={fail} assemblies={assemblyCount} private={privateBytes / 1048576.0:0.0} MB ws={workingSet / 1048576.0:0.0} MB jit={jit} uptime={uptime} ms\r\n"));
		report.Append("\r\nassemblies when the test began:\r\n").Append(assembliesAtBegin.Replace("\n", "\r\n")).Append("\r\nassemblies at the end:\r\n").Append(assemblies.Replace("\n", "\r\n"));
		report.Append("\r\n").Append(timeline);
		string json = FormattableString.Invariant($"{{\"pass\":{pass},\"fail\":{fail},\"assemblies\":{assemblyCount},\"privateBytes\":{privateBytes},\"workingSet\":{workingSet},\"jit\":{jit},\"uptimeMs\":{uptime}}}");
		File.WriteAllText(Path.Combine(dir, "report.txt"), report.ToString());
		File.WriteAllText(Path.Combine(dir, "result.json"), json);
		app.Shutdown(fail == 0 ? 0 : 1);
	}

	private static string AssemblyNames()
	{
		StringBuilder sb = new StringBuilder();
		foreach (System.Reflection.Assembly a in AppDomain.CurrentDomain.GetAssemblies())
		{
			sb.Append(a.GetName().Name).Append('\n');
		}
		return sb.ToString();
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct PROCESS_MEMORY_COUNTERS_EX
	{
		public uint cb;
		public uint PageFaultCount;
		public nuint PeakWorkingSetSize;
		public nuint WorkingSetSize;
		public nuint QuotaPeakPagedPoolUsage;
		public nuint QuotaPagedPoolUsage;
		public nuint QuotaPeakNonPagedPoolUsage;
		public nuint QuotaNonPagedPoolUsage;
		public nuint PagefileUsage;
		public nuint PeakPagefileUsage;
		public nuint PrivateUsage;
	}

	[DllImport("kernel32.dll")]
	private static extern nint GetCurrentProcess();

	[DllImport("kernel32.dll")]
	private static extern bool K32GetProcessMemoryInfo(nint process, ref PROCESS_MEMORY_COUNTERS_EX counters, uint size);
}
