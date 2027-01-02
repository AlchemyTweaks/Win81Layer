using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Win81Layer;

public static class NativeShell
{
	private static readonly string[] Hosts = new string[3] { "StartMenuExperienceHost", "SearchApp", "SearchHost" };

	internal static string[] HostNames => Hosts;

	private const string StartHost = "StartMenuExperienceHost";

	private const uint PROCESS_SET_QUOTA = 256u;

	private const uint PROCESS_QUERY_INFORMATION = 1024u;

	private const uint PROCESS_SUSPEND_RESUME = 2048u;

	private const int MaxResumePasses = 16;

	private const string SuspensionEventName = "Local\\Win81Layer.NativeShellSuspended.v1";

	internal static readonly object SuspensionGate = new object();

	// Blocked (under SuspensionGate) by every resume path and unblocked by a successful claim: while blocked, the warden's
	// passes refuse to suspend anything, so a resume on exit can never be followed by a late re-suspend.
	internal static readonly SuspensionGuard Guard = new SuspensionGuard(SuspensionGate, SuspensionHeldLocked);

	private static EventWaitHandle? _suspensionEvent;

	private static bool _localSuspensionClaim;

	// Windows waits for a host that it has just started: put to rest at that moment, it counts as hanging, and what comes after it
	// waits too (measured: the programs of the sign-in never started). So a host first gets the time to come up.
	private const int SettleMs = 10000;

	private static readonly uint OwnSession = ProcessIdToSessionId((uint)Environment.ProcessId, out uint s) ? s : uint.MaxValue;

	// Somebody else can be signed in on this PC at the same time. Their Start and Search are their own affair: nothing of ours would
	// wake them again there. (The launcher runs with all rights where it can, so it does reach them.)
	internal static bool OfThisUser(uint session) => session == OwnSession || OwnSession == uint.MaxValue;

	[DllImport("kernel32.dll")]
	private static extern bool ProcessIdToSessionId(uint pid, out uint session);

	// How many milliseconds are left of that time; `h` needs PROCESS_QUERY_LIMITED_INFORMATION.
	internal static int Settling(nint h)
	{
		if (!GetProcessTimes(h, out long made, out _, out _, out _))
		{
			return 0;
		}
		long age = (DateTime.UtcNow.ToFileTimeUtc() - made) / 10000L;
		return age is >= 0L and < SettleMs ? (int)(SettleMs - age) : 0;
	}

	[DllImport("kernel32.dll")]
	private static extern bool GetProcessTimes(nint h, out long made, out long ended, out long kernel, out long user);

	public static void TrimHosts()
	{
		PerfProbe.Refuse("NativeShell.TrimHosts");
		string[] hosts = Hosts;
		foreach (string name in hosts)
		{
			Process[] processesByName = Process.GetProcessesByName(name);
			foreach (Process p in processesByName)
			{
				try
				{
					nint h = OpenProcess(1280u, inherit: false, (uint)p.Id);
					if (h != IntPtr.Zero)
					{
						if (Settling(h) == 0)
						{
							EmptyWorkingSet(h);
						}
						CloseHandle(h);
					}
				}
				catch
				{
				}
				finally
				{
					p.Dispose();
				}
			}
		}
	}

	// Trim the launcher's OWN working set. Pages fault back in on next use, but idle RAM — decoded Start tile art,
	// flyout surfaces, GC segments freed after heavy UI — is returned to the OS, cutting the Task-Manager footprint.
	// Cheap; only call at natural idle points (Start/flyout close, slow idle tick), never per-frame.
	// pages: the pages in memory too, not only what is free in the heaps. They come back one by one as they are used again.
	// heaps: what is free in Windows' heaps (HeapOptimizeResources, 0.5 to 1.5 MB). It takes half a millisecond, but 12 s after the
	// sign-in of a small PC it took 4.0 to 4.7 s in 10 of 12 starts, and whoever wants memory meanwhile stands still. Where it was slow
	// once it is left alone. (Nothing of this runs at the start any more.)
	public static void TrimSelf(bool pages = true, bool heaps = true)
	{
		if (heaps && !_heapsSlow)
		{
			long began = Environment.TickCount64;
			try
			{
				HeapOptimizeResourcesInformation info = new HeapOptimizeResourcesInformation
				{
					Version = 1u,
					Flags = 0u
				};
				HeapSetInformation(IntPtr.Zero, HeapOptimizeResources, ref info, (nuint)Marshal.SizeOf<HeapOptimizeResourcesInformation>());
			}
			catch
			{
			}
			long took = Environment.TickCount64 - began;
			if (took > 300L)
			{
				_heapsSlow = true;
				Logger.Log($"[idle] what is free in the heaps took {took} ms to give back: not done again in this run");
			}
		}
		if (!pages)
		{
			return;
		}
		try
		{
			EmptyWorkingSet(GetCurrentProcess());
		}
		catch
		{
		}
	}

	public static void SuspendStartHost()
	{
		PerfProbe.Refuse("NativeShell.SuspendStartHost");
		ForEachStartHost(NtSuspendProcess, "suspended");
	}

	public static void ResumeStartHost()
	{
		PerfProbe.Refuse("NativeShell.ResumeStartHost");
		ForEachStartHost(NtResumeProcess, "resumed");
	}

	// Broaden supersession to the Search UI hosts too (Win10 SearchApp / Win11 SearchHost). Same reversible
	// NtSuspend/NtResume as Start; Hosts[] already lists all three. Foreground-guarded so a visible host is never frozen.
	public static void SuspendShellHosts()
	{
		PerfProbe.Refuse("NativeShell.SuspendShellHosts");
		if (!TryClaimSuspension())
		{
			Logger.Log("Native shell hosts already suspended by this launcher session; nesting avoided");
			return;
		}
		ForEachHost(Hosts, NtSuspendProcess, "suspended");
		TrimHosts();
		Logger.Log("Native shell hosts suspended and working sets trimmed; restart-loop termination avoided");
		NativeHostWarden.RequestPass("suspended");   // registers the exit watches that catch a respawn
	}

	// Taking the lock waits for a warden pass in flight; once blocked no later pass suspends anything.
	private static void BlockWardenPasses()
	{
		Guard.Block();
		try { NativeHostWarden.CancelWatches(); } catch { }
	}

	public static void ResumeShellHosts()
	{
		PerfProbe.Refuse("NativeShell.ResumeShellHosts");
		BlockWardenPasses();
		ForEachHost(Hosts, NtResumeProcess, "resumed");
		ReleaseSuspensionClaim();
	}

	// Unconditional resume of every host we ever suspend. Resume drains nested suspend counts left by an older build or
	// an unclean exit, while a running process remains unchanged.
	public static void ResumeAll()
	{
		PerfProbe.Refuse("NativeShell.ResumeAll");
		BlockWardenPasses();
		ForEachHost(Hosts, NtResumeProcess, "resumed(all)");
		ReleaseSuspensionClaim();
	}

	// Keep native hosts DORMANT over time — the real, churn-free way to minimise their resource use. If Windows has
	// respawned (or freshly spun up) a host since we suspended it, suspend the new instance and trim it back to ~0
	// working set. Deliberately NOT a kill: empirically, TERMINATING StartMenuExperienceHost/SearchHost makes Windows
	// proactively relaunch a fresh copy at full memory (a killed host is gone, so the OS restarts it), which is worse;
	// a SUSPENDED host still exists, so the OS never relaunches it and it sits at WS ~0. Only suspends hosts that are
	// not already suspended (no nested suspend counts) and never freezes a foreground host. One synchronous warden pass;
	// the shell itself schedules passes on a pool thread (NativeHostWarden).
	public static void ReassertSuspension()
	{
		PerfProbe.Refuse("NativeShell.ReassertSuspension");
		NativeHostWarden.RunPass("reassert");
	}

	// One warden pass (NativeHostWarden.RunPass holds its own pass lock). Under SuspensionGate: refuses while a resume is
	// pending or this session does not hold the suspension; reads one snapshot; suspends and trims each host that is
	// running and not in the foreground. Returns the pids to watch for exit (every host present), or null.
	internal static System.Collections.Generic.List<uint>? WardenPassLocked(SystemProcessSnapshot snap, SystemProcessSnapshot.HostInfo[] found, string reason)
	{
		if (PerfProbe.Active || !SettingsStore.FastSnapshot.SuspendNativeStart)
		{
			return null;
		}
		return Guard.Run(delegate
		{
			uint fgPid = 0u;
			nint fg = GetForegroundWindow();
			if (fg != IntPtr.Zero)
			{
				GetWindowThreadProcessId(fg, out fgPid);
			}
			if (!snap.Refresh())
			{
				return null!;
			}
			int n = snap.FindProcesses(Hosts, found);
			System.Collections.Generic.List<uint> watch = new System.Collections.Generic.List<uint>(n);
			for (int i = 0; i < n; i++)
			{
				SystemProcessSnapshot.HostInfo h = found[i];
				if (!OfThisUser(h.Session))
				{
					continue;
				}
				if (h.SuspendedThreads > 0)
				{
					watch.Add(h.Pid);   // already dormant: no second suspend (no nested counts) and no re-trim
					continue;
				}
				if ((fgPid != 0u && h.Pid == fgPid) || OnScreen(h.Pid))
				{
					continue;   // never freeze a host that currently owns the foreground window
				}
				nint hs = OpenProcess(PROCESS_SUSPEND_RESUME | 0x1000u, inherit: false, h.Pid);
				if (hs == IntPtr.Zero)
				{
					continue;
				}
				if (Settling(hs) is > 0 and int left)
				{
					CloseHandle(hs);
					NativeHostWarden.RequestPassAfter(left + 100, "settled");
					watch.Add(h.Pid);
					continue;
				}
				NtSuspendProcess(hs);
				CloseHandle(hs);
				nint ht = OpenProcess(1280u, inherit: false, h.Pid);
				if (ht != IntPtr.Zero)
				{
					EmptyWorkingSet(ht);
					CloseHandle(ht);
				}
				Logger.Log($"Native host {Hosts[h.NameIndex]} {(reason == "settled" ? "suspended, it had the time to come up" : "re-suspended, respawn caught")} (pid {h.Pid}, {reason})");
				watch.Add(h.Pid);
			}
			return watch;
		});
	}

	private static bool SuspensionHeldLocked()
	{
		if (_localSuspensionClaim)
		{
			return true;
		}
		try
		{
			return SuspensionMarker().WaitOne(0);
		}
		catch
		{
			return false;
		}
	}

	private static void ForEachStartHost(Func<nint, uint> action, string verb)
	{
		ForEachHost(new string[1] { "StartMenuExperienceHost" }, action, verb);
	}

	// A host whose panel is on the screen, with or without the keyboard: put to rest now, it would stay there as a picture.
	// (A closed panel's window still counts as visible, but it is cloaked.) A later pass finds it closed.
	private static unsafe bool OnScreen(uint pid)
	{
		nint w = IntPtr.Zero;
		while ((w = FindWindowEx(IntPtr.Zero, w, "Windows.UI.Core.CoreWindow", null)) != IntPtr.Zero)
		{
			GetWindowThreadProcessId(w, out uint of);
			int cloaked = 0;
			if (of == pid && IsWindowVisible(w) && DwmGetWindowAttribute(w, 14, &cloaked, sizeof(int)) == 0 && cloaked == 0)
			{
				return true;
			}
		}
		return false;
	}

	private static void ForEachHost(string[] names, Func<nint, uint> action, string verb)
	{
		// Only the suspend direction needs the foreground guard (resume is always safe).
		uint fgPid = 0u;
		if (action == NtSuspendProcess)
		{
			nint fg = GetForegroundWindow();
			if (fg != IntPtr.Zero)
			{
				GetWindowThreadProcessId(fg, out fgPid);
			}
		}
		foreach (string name in names)
		{
			Process[] processesByName = Process.GetProcessesByName(name);
			foreach (Process p in processesByName)
			{
				try
				{
					if (action == NtSuspendProcess && (!OfThisUser((uint)p.SessionId) || (fgPid != 0u && (uint)p.Id == fgPid) || OnScreen((uint)p.Id)))
					{
						continue;   // never freeze a host that currently owns the foreground window
					}
					nint h = OpenProcess(2048u | 0x1000u, inherit: false, (uint)p.Id);
					if (h != IntPtr.Zero)
					{
						if (action == NtSuspendProcess && Settling(h) is > 0 and int left)
						{
							CloseHandle(h);
							NativeHostWarden.RequestPassAfter(left + 100, "settled");
							continue;
						}
						uint status = 0u;
						int passes = 1;
						if (action == NtResumeProcess)
						{
							passes = 0;
							do
							{
								status = NtResumeProcess(h);
								passes++;
								if (!HasSuspendedThreads(p.Id))
								{
									break;
								}
								Thread.Sleep(5);
							}
							while (passes < MaxResumePasses);
						}
						else
						{
							status = NtSuspendProcess(h);
						}
						CloseHandle(h);
						bool suspendedRemaining = HasSuspendedThreads(p.Id);
						Logger.Log($"Native host {name} {verb} (pid {p.Id}, passes={passes}, status=0x{status:X8}, suspendedRemaining={suspendedRemaining})");
					}
				}
				catch (Exception ex)
				{
					Logger.Log("Native host " + name + " " + verb + " failed: " + ex.Message);
				}
				finally
				{
					p.Dispose();
				}
			}
		}
	}

	private static bool TryClaimSuspension()
	{
		lock (SuspensionGate)
		{
			try
			{
				EventWaitHandle marker = SuspensionMarker();
				if (marker.WaitOne(0))
				{
					return false;
				}
				marker.Set();
				Guard.Unblock();
				return true;
			}
			catch (Exception ex)
			{
				Logger.Log("Native shell suspension marker failed; using process-local claim: " + ex.Message);
				if (_localSuspensionClaim)
				{
					return false;
				}
				_localSuspensionClaim = true;
				Guard.Unblock();
				return true;
			}
		}
	}

	private static void ReleaseSuspensionClaim()
	{
		lock (SuspensionGate)
		{
			_localSuspensionClaim = false;
			try { SuspensionMarker().Reset(); } catch { }
		}
	}

	private static EventWaitHandle SuspensionMarker()
	{
		return _suspensionEvent ??= new EventWaitHandle(false, EventResetMode.ManualReset, SuspensionEventName);
	}

	private static bool HasSuspendedThreads(int processId)
	{
		return CountSuspendedThreads(processId).suspended > 0;
	}

	private static (int total, int suspended) CountSuspendedThreads(int processId)
	{
		int total = 0;
		int suspended = 0;
		try
		{
			using Process process = Process.GetProcessById(processId);
			foreach (ProcessThread thread in process.Threads)
			{
				try
				{
					total++;
					if (thread.ThreadState == System.Diagnostics.ThreadState.Wait
						&& thread.WaitReason == ThreadWaitReason.Suspended)
					{
						suspended++;
					}
				}
				catch
				{
				}
			}
		}
		catch
		{
		}
		return (total, suspended);
	}

	private const int HeapOptimizeResources = 3;

	private static volatile bool _heapsSlow;

	[StructLayout(LayoutKind.Sequential)]
	private struct HeapOptimizeResourcesInformation
	{
		public uint Version;

		public uint Flags;
	}

	[DllImport("kernel32.dll")]
	private static extern bool HeapSetInformation(nint heapHandle, int heapInformationClass, ref HeapOptimizeResourcesInformation heapInformation, nuint heapInformationLength);

	[DllImport("psapi.dll")]
	private static extern bool EmptyWorkingSet(nint hProcess);

	[DllImport("kernel32.dll")]
	private static extern nint GetCurrentProcess();

	[DllImport("kernel32.dll")]
	private static extern nint OpenProcess(uint access, bool inherit, uint pid);

	[DllImport("kernel32.dll")]
	private static extern bool CloseHandle(nint h);

	[DllImport("ntdll.dll")]
	private static extern uint NtSuspendProcess(nint h);

	[DllImport("ntdll.dll")]
	private static extern uint NtResumeProcess(nint h);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint FindWindowEx(nint parent, nint after, string kind, string? title);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint window);

	[DllImport("dwmapi.dll")]
	private static extern unsafe int DwmGetWindowAttribute(nint window, int what, int* value, int size);

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hWnd, out uint pid);
}
