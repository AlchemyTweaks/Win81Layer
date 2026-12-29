#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace Win81Layer;

// --activitytest <dir> after [live|hard|soft [pages]]: what the task manager leaves in memory when it is closed, and what of it can go back
internal static partial class SeasonalDiagnostics
{
	private sealed record Held(double Private, double Committed, double Heap, double Native, double Stacks, double Code, double Rest, int Threads, string Big);

	private static Held Holds()
	{
		using Process own = Process.GetCurrentProcess();
		double mb = 1048576.0, stacks = 0.0, code = 0.0, all = 0.0;
		Dictionary<nint, (double Size, bool Guard, bool Exec)> blocks = new Dictionary<nint, (double, bool, bool)>();
		nint at = 0;
		while (VirtualQuery(at, out MemoryPart r, (nuint)Marshal.SizeOf<MemoryPart>()) != 0)
		{
			if (r.State == 0x1000u && r.Kind == 0x20000u)   // committed and private
			{
				blocks.TryGetValue(r.Block, out (double Size, bool Guard, bool Exec) b);
				blocks[r.Block] = (b.Size + (double)r.Size / mb, b.Guard || (r.Protect & 0x100u) != 0, b.Exec || (r.Protect & 0xF0u) != 0);
				all += (double)r.Size / mb;
			}
			nint next = r.Base + (nint)r.Size;
			if (next <= at)
			{
				break;
			}
			at = next;
		}
		stacks = blocks.Values.Where(b => b.Guard).Sum(b => b.Size);
		code = blocks.Values.Where(b => b.Exec && !b.Guard).Sum(b => b.Size);
		nint[] heaps = new nint[256];
		double native = 0.0;
		uint count = Math.Min(256u, GetProcessHeaps(256u, heaps));
		for (int i = 0; i < count; i++)
		{
			HeapSum s = new HeapSum { Size = (uint)Marshal.SizeOf<HeapSum>() };
			if (HeapSummary(heaps[i], 0u, ref s))
			{
				native += (double)s.Committed / mb;
			}
		}
		GCMemoryInfo g = GC.GetGCMemoryInfo();
		double committed = g.TotalCommittedBytes / mb;
		string big = string.Join(", ", blocks.Values.Where(b => !b.Guard && b.Size >= 1.0).OrderByDescending(b => b.Size).Take(12).Select(b => b.Size.ToString("0.0") + (b.Exec ? "x" : "")));
		return new Held(own.PrivateMemorySize64 / mb, committed, GC.GetTotalMemory(false) / mb, native, stacks, code, own.PrivateMemorySize64 / mb - committed - native - stacks - code, own.Threads.Count, big);
	}

	private static string _unowned = "";

	// Whose a block is: the module most of the addresses in it point to.
	private static unsafe Dictionary<string, double> Owners(double least)
	{
		using Process own = Process.GetCurrentProcess();
		(nint From, nint To, string Name)[] modules = own.Modules.Cast<ProcessModule>().Select(m => (m.BaseAddress, m.BaseAddress + m.ModuleMemorySize, m.ModuleName)).OrderBy(m => m.BaseAddress).ToArray();
		nint[] starts = modules.Select(m => m.From).ToArray();
		Dictionary<nint, (double Size, Dictionary<int, int> To)> blocks = new Dictionary<nint, (double, Dictionary<int, int>)>();
		nint at = 0;
		while (VirtualQuery(at, out MemoryPart r, (nuint)Marshal.SizeOf<MemoryPart>()) != 0)
		{
			if (r.State == 0x1000u && r.Kind == 0x20000u && (r.Protect & 0x101u) == 0)
			{
				if (!blocks.TryGetValue(r.Block, out (double Size, Dictionary<int, int> To) b))
				{
					b = (0.0, new Dictionary<int, int>());
				}
				blocks[r.Block] = (b.Size + (double)r.Size / 1048576.0, b.To);
				byte[] copy = new byte[65536];
				for (nint off = 0; off < (nint)r.Size; off += 65536)
				{
					int want = (int)Math.Min(65536L, (long)((nint)r.Size - off));
					if (!ReadProcessMemory(-1, r.Base + off, copy, want, out _))
					{
						continue;
					}
					fixed (byte* c = copy)
					{
						for (int i = 0; i + 8 <= want; i += 8)
						{
							nint v = *(nint*)(c + i);
							if (v < starts[0] || v >= modules[^1].To)
							{
								continue;
							}
							int m = Array.BinarySearch(starts, v);
							m = m >= 0 ? m : ~m - 1;
							if (m >= 0 && v < modules[m].To)
							{
								b.To[m] = b.To.GetValueOrDefault(m) + 1;
							}
						}
					}
				}
			}
			nint next = r.Base + (nint)r.Size;
			if (next <= at)
			{
				break;
			}
			at = next;
		}
		_unowned = string.Join(" ", blocks.Where(b => b.Value.To.Count == 0 && b.Value.Size >= 0.25).OrderByDescending(b => b.Value.Size).Select(b => b.Value.Size.ToString("0.00")));
		Dictionary<string, double> sum = new Dictionary<string, double>();
		foreach ((double size, Dictionary<int, int> to) in blocks.Values)
		{
			string who = to.Count == 0 ? "(none)" : modules[to.MaxBy(x => x.Value).Key].Name + (to.Values.Max() * 8 < size * 1048576.0 * 0.002 ? "?" : "");
			sum[who] = sum.GetValueOrDefault(who) + size;
		}
		return sum.Where(x => x.Value >= least).OrderByDescending(x => x.Value).ToDictionary(x => x.Key, x => x.Value);
	}

	// how: "live" as the shell draws, "hard" or "soft" drawing of the window; pages: which ones are looked at, with commas
	private static int RunActivityAfter(string outDir, string how, string pages)
	{
		Notes n = new Notes(Path.Combine(outDir, "activity-after.txt"));
		SettingsStore.DiagnosticsOverride = SettingsStore.Load();
		SettingsStore.DiagnosticsOverride.ActivityKept = "";
		HashSet<string> known = new HashSet<string>();
		void Say(string when)
		{
			Held h = Holds();
			using Process own = Process.GetCurrentProcess();
			string[] fresh = own.Modules.Cast<ProcessModule>().Select(m => m.ModuleName).Where(m => known.Add(m)).ToArray();
			n.Say($"{when,-34} private {h.Private,6:0.0}  .NET {h.Committed,5:0.0} (used {h.Heap,4:0.0})  Windows heaps {h.Native,5:0.0}  stacks {h.Stacks,4:0.0}  code {h.Code,4:0.0}  other {h.Rest,5:0.0}  threads {h.Threads}");
			n.Say("     blocks over 1 MB: " + h.Big + (when.StartsWith("start") || fresh.Length == 0 ? "" : "   new: " + string.Join(" ", fresh)));
		}
		Dictionary<string, double> owned = new Dictionary<string, double>();
		void Whose(string when)
		{
			Dictionary<string, double> now = Owners(0.0);
			n.Say($"  {when}, more than before, by owner: " + string.Join(", ", now.Select(x => (x.Key, More: x.Value - owned.GetValueOrDefault(x.Key))).Where(x => Math.Abs(x.More) >= 0.4).OrderByDescending(x => x.More).Select(x => $"{x.Key} {x.More:+0.0;-0.0}")) + "; blocks of nobody: " + _unowned);
			if (owned.Count == 0)
			{
				owned = now;
			}
		}
		void Back(string when)
		{
			GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
			GC.WaitForPendingFinalizers();
			GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
			Say(when + ": .NET gives back");
			NativeShell.TrimSelf();
			Say(when + ": heaps too");
		}
		Rect work = SystemParameters.WorkArea;
		try
		{
			if (how == "live")
			{
				App.ApplyProcessRenderMode(new AppSettings { ProcessSoftwareRender = true });   // as the shell itself does
			}
			// something of the shell's own drawn first, as there always is
			Window plain = new Window { Width = 300.0, Height = 200.0, Left = work.Right - 320.0, Top = work.Bottom - 220.0, WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false, Content = new ScrollViewer { Content = new TextBlock { Text = "test", FontFamily = ActivityWindow.Ui } } };
			plain.Show();
			Until(() => false, 1500);
			Back("start");
			Whose("start");
			for (int round = 1; round <= 2; round++)
			{
				bool hub = pages.StartsWith("hub", StringComparison.Ordinal);
				Window w = hub ? new PcSettingsWindow(null!) { ShowActivated = false, ShowInTaskbar = false } : new ActivityWindow("Programs") { ShowActivated = false, ShowInTaskbar = false };
				w.WindowStartupLocation = WindowStartupLocation.Manual;
				(w.Width, w.Height, w.Left, w.Top) = (900.0, 600.0, work.Right - 910.0, work.Bottom - 610.0);
				if (w is PcSettingsWindow first)
				{
					first.OpenCategory("home");
				}
				if (how == "soft")
				{
					w.SourceInitialized += delegate { ((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(w)).CompositionTarget.RenderMode = System.Windows.Interop.RenderMode.SoftwareOnly; };
				}
				w.Show();
				Until(() => false, hub ? 1500 : 3000);
				foreach (string p in pages.Split(',', StringSplitOptions.RemoveEmptyEntries).Skip(hub ? 1 : 0))
				{
					if (w is PcSettingsWindow set)
					{
						set.OpenCategory(p);
					}
					else
					{
						((ActivityWindow)w).Open(p);
					}
					Until(() => false, hub ? 700 : 1500);
				}
				Say("open " + round);
				w.Close();
				w = null!;
				Until(() => false, 1000);
				Say("closed " + round);
				System.Threading.Tasks.Task back = AfterWindow.GiveBack(test: true);
				Until(() => back.IsCompleted, 5000);
				Say("closed " + round + ", given back: heaps too");
				Whose("closed " + round);
			}
			Until(() => false, 16000);
			Say("16 s later");
			plain.Close();
		}
		finally
		{
			SettingsStore.DiagnosticsOverride = null;
		}
		return 0;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct MemoryPart
	{
		public nint Base, Block;
		public uint BlockProtect;
		public ushort Partition;
		public nuint Size;
		public uint State, Protect, Kind;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct HeapSum
	{
		public uint Size;
		public nuint Allocated, Committed, Reserved, MaxReserve;
	}

	[DllImport("kernel32.dll")] private static extern nuint VirtualQuery(nint at, out MemoryPart r, nuint size);
	[DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(nint process, nint at, byte[] into, nint size, out nint read);
	[DllImport("kernel32.dll")] private static extern uint GetProcessHeaps(uint count, nint[] heaps);
	[DllImport("kernel32.dll")] private static extern bool HeapSummary(nint heap, uint flags, ref HeapSum sum);
}
