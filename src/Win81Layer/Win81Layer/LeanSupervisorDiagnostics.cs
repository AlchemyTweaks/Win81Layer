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
