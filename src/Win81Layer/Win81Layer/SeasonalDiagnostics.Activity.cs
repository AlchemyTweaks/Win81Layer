#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// --activitytest <dir> checks|dark|light: the readings behind the Activity window, and the window itself off the screens. What it
// suspends, ends or takes a file from are only programs it started itself; services and sessions are only read.
internal static partial class SeasonalDiagnostics
{
	internal static void BeginActivity(Application app, string[] args)
	{
		int at = Array.IndexOf(args, "--activitytest");
		string outDir = args[at + 1], what = args.Length > at + 2 ? args[at + 2] : "checks";
		app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)delegate
		{
			int code = 2;
			try
			{
				Directory.CreateDirectory(outDir);
				code = what switch { "dark" or "light" => RunActivityWindow(outDir, what == "dark"), "rough" => RunActivityRough(outDir), "leaks" => RunActivityLeaks(outDir, args.Length > at + 3 ? args[at + 3] : null), "numbers" => RunActivityNumbers(outDir), "backdrop" => RunBackdrop(outDir, args.Length > at + 3 ? int.Parse(args[at + 3]) : 3), "open" => RunActivityOpen(outDir, args.Length > at + 3 && args[at + 3] == "rehearsed"), "after" => RunActivityAfter(outDir, args.Length > at + 3 ? args[at + 3] : "live", args.Length > at + 4 ? args[at + 4] : ""), _ => RunActivity(outDir) };
			}
			catch (Exception ex)
			{
				File.WriteAllText(Path.Combine(outDir, "activity-error.txt"), "FAIL " + ex);
			}
			finally
			{
				app.Shutdown(code);
			}
		});
	}

	private sealed class Notes
	{
		private readonly string _file;
		private readonly List<string> _lines = new List<string>();
		internal int Bad;
		internal Notes(string file) => _file = file;
		internal void Check(string name, bool ok, string note = "")
		{
			Bad += ok ? 0 : 1;
			Say((ok ? "PASS " : "FAIL ") + name + (note.Length > 0 ? "  " + note : ""));
		}
		internal void Say(string line)
		{
			_lines.Add(line);
			File.WriteAllLines(_file, _lines);
		}
	}

	private static Process Quiet(string exe, string args) => Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true })!;

	// Waits without doing anything itself, for the measurements.
	private static void Rest(int ms)
	{
		DispatcherFrame frame = new DispatcherFrame();
		DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
		t.Tick += delegate { frame.Continue = false; };
		t.Start();
		Dispatcher.PushFrame(frame);
		t.Stop();
	}

	private static List<string[]> Peer(params string[] what)
	{
		Task<List<string[]>> t = Inspector.Ask(25000, what);
		Until(() => t.IsCompleted, 26000);
		return t.IsCompleted ? t.Result : new List<string[]>();
	}

	private static string At(string[] l, int i) => i < l.Length ? l[i] : "";

	private static int RunActivity(string outDir)
	{
		Notes n = new Notes(Path.Combine(outDir, "activity-checks.txt"));
		string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows), sys = win + @"\System32\";
		string dir = Path.Combine(Path.GetTempPath(), "Win81Layer activity " + Environment.ProcessId);
		Directory.CreateDirectory(dir);
		string held = Path.Combine(dir, "held by a test.txt");
		List<Process> mine = new List<Process>();
		TcpListener ear = new TcpListener(IPAddress.Loopback, 0);
		try
		{
			// small things
			uint[] every = Process.GetProcesses().Select(p => { using (p) { return (uint)p.Id; } }).Where(p => p > 4u).ToArray();
			Stopwatch ask = Stopwatch.StartNew();
			string?[] told = every.Select(ProcessPaths.Ask).ToArray();
			double took = ask.Elapsed.TotalMilliseconds;
			int same = 0, open = 0;
			string other = "";
			for (int i = 0; i < every.Length; i++)
			{
				if (ProcessPaths.Opened(every[i]) is string p)
				{
					open++;
					bool alike = p.Equals(told[i], StringComparison.OrdinalIgnoreCase);
					same += alike ? 1 : 0;
					other += alike || told[i] == null ? "" : p + " / " + told[i] + "; ";
				}
			}
			n.Check("paths", other.Length == 0 && same >= open - 3 && same > 20, $"{same} of {open} the same, {took:0.0} ms for {every.Length}; {other}");
			n.Check("order", string.Join(",", ActivityWindow.Ordered(new[] { "b", "", "A", "c" }, true, s => s, s => s)) == "A,b,c," && string.Join(",", ActivityWindow.Ordered(new[] { "b", "", "A", "c" }, false, s => s, s => s)) == "c,b,A,"
				&& string.Join(",", ActivityWindow.Ordered(new[] { 3, 1, 2 }, false, i => i, i => "")) == "3,2,1");
			n.Check("scale", ActivityLine.Above(0.0) == 1024.0 && ActivityLine.Above(1500.0) == 2048.0 && ActivityLine.Above(300 * 1024.0) == 500 * 1024.0 && ActivityLine.Above(1048576.0 * 1.2) == 2097152.0 && ActivityLine.Above(1024.0 * 1001.0) == 1048576.0);
			(string[] with, string[] without) = LivePage.Terms(" chrome  -cache settings - ");
			n.Check("filter-words", string.Join(",", with) == "chrome,settings" && string.Join(",", without) == "cache");
			n.Check("arguments", ProcessActs.ArgumentsOf("\"C:\\a b\\c.exe\" --x \"y z\"") == "--x \"y z\"" && ProcessActs.ArgumentsOf(@"C:\a\c.exe") == "" && ProcessActs.ArgumentsOf(@"C:\a\c.exe -x") == "-x");

			// a program of ours that keeps a file open: ping writes into it
			Process cmd = Quiet(sys + "cmd.exe", "/d /c ping.exe -n 120 127.0.0.1 > \"" + held + "\"");
			mine.Add(cmd);
			ProcessTable table = new ProcessTable();
			ProcessRow ping = default;
			Until(() => table.Refresh() && (ping = table.Rows.FirstOrDefault(r => r.Parent == (uint)cmd.Id && r.Name.Equals("PING.EXE", StringComparison.OrdinalIgnoreCase))).Pid != 0u, 5000);
			n.Check("child", ping.Pid != 0u);

			// the helper
			Stopwatch sw = Stopwatch.StartNew();
			List<string[]> modules = Peer("modules", ping.Pid.ToString());
			long tModules = sw.ElapsedMilliseconds;
			n.Check("modules", modules.Any(m => At(m, 0).Equals("ntdll.dll", StringComparison.OrdinalIgnoreCase) && At(m, 6).EndsWith(@"\ntdll.dll", StringComparison.OrdinalIgnoreCase) && At(m, 5).StartsWith("0x") && At(m, 2).Contains("Microsoft")), modules.Count + " files, " + tModules + " ms; " + string.Join(" | ", modules.FirstOrDefault() ?? Array.Empty<string>()));
			sw.Restart();
			List<string[]> handles = Peer("handles", ping.Pid.ToString());
			string[]? file = handles.FirstOrDefault(h => At(h, 0) == "File" && At(h, 2).EndsWith("held by a test.txt", StringComparison.OrdinalIgnoreCase));
			n.Check("handles", file != null && At(file, 2).Equals(held, StringComparison.OrdinalIgnoreCase), handles.Count + " handles, " + sw.ElapsedMilliseconds + " ms; " + (file == null ? string.Join(" / ", handles.Take(6).Select(h => string.Join(",", h))) : At(file, 1) + " " + At(file, 3)));
			List<string[]> env = Peer("environment", ping.Pid.ToString());
			n.Check("environment", env.Any(e => At(e, 0) == "dir") && env.Any(e => At(e, 0) == "env" && At(e, 1).Equals("windir", StringComparison.OrdinalIgnoreCase) && At(e, 2).Equals(win, StringComparison.OrdinalIgnoreCase)), env.Count + " lines");
			List<string[]> threads = Peer("threads", ping.Pid.ToString());
			n.Check("threads", threads.Count > 0 && threads.Any(t => At(t, 2).Contains('+') || At(t, 2).Contains('!')), string.Join(" | ", threads.FirstOrDefault() ?? Array.Empty<string>()));
			sw.Restart();
			List<string[]> found = Peer("find", "held by a test");
			n.Check("find", found.Any(f => At(f, 0) == ping.Pid.ToString() && At(f, 1) == "File"), found.Count + " places, " + sw.ElapsedMilliseconds + " ms");
			sw.Restart();
			List<string[]> dll = Peer("find", "ws2_32.dll");
			n.Check("find-dll", dll.Any(f => At(f, 0) == ping.Pid.ToString() && At(f, 1) == "Module"), dll.Count + " places, " + sw.ElapsedMilliseconds + " ms");
			sw.Restart();
			List<string[]> objects = Peer("objects");
			n.Check("objects", objects.Count(o => At(o, 0) == "F") > 100 && objects.Count(o => At(o, 0) == "K") > 100, objects.Count + " names, " + sw.ElapsedMilliseconds + " ms");

			// taking the file away: a wrong name first, which has to be refused
			if (file != null)
			{
				string number = Convert.ToInt64(At(file, 1), 16).ToString();
				List<string[]> wrong = Peer("close", ping.Pid.ToString(), number, "another file"), right = Peer("close", ping.Pid.ToString(), number, At(file, 2));
				bool gone = !Peer("handles", ping.Pid.ToString()).Any(h => At(h, 2).EndsWith("held by a test.txt", StringComparison.OrdinalIgnoreCase));
				n.Check("close", At(wrong.FirstOrDefault() ?? new[] { "" }, 0) != "ok" && At(right.FirstOrDefault() ?? new[] { "" }, 0) == "ok" && gone, string.Join(",", wrong.FirstOrDefault() ?? Array.Empty<string>()) + " / " + string.Join(",", right.FirstOrDefault() ?? Array.Empty<string>()));
			}

			// every process
			ear.Start();
			int port = ((IPEndPoint)ear.LocalEndpoint).Port;
			using (ProcessModel model = new ProcessModel())
			{
				sw.Restart();
				ProcessModel.Sample one = model.Read(true, false, true)!;
				double first = sw.Elapsed.TotalMilliseconds;
				model.Take(one);
				Thread.Sleep(1000);
				double best = double.MaxValue;
				long bytes = 0L;
				for (int i = 0; i < 5; i++)
				{
					long b0 = GC.GetAllocatedBytesForCurrentThread();
					sw.Restart();
					ProcessModel.Sample s = model.Read(true, false, true)!;
					best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
					bytes = GC.GetAllocatedBytesForCurrentThread() - b0;
					model.Take(s);
					Thread.Sleep(300);
				}
				Proc self = model.All.Values.First(p => p.Row.Pid == (uint)Environment.ProcessId), child = model.All.Values.First(p => p.Row.Pid == ping.Pid);
				double sum = model.All.Values.Where(p => p.Row.Pid != 0u).Sum(p => p.Cpu);
				n.Check("processes", model.All.Count > 80 && self.Launcher && child.Facts.Path!.EndsWith("PING.EXE", StringComparison.OrdinalIgnoreCase) && child.Facts.Command.Contains("-n 120") && child.Facts.User.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase)
					&& model.ParentOf(child, model.All.Values.GroupBy(p => p.Row.Pid).ToDictionary(g => g.Key, g => g.First()))?.Row.Pid == (uint)cmd.Id && Math.Abs(sum + model.Idle - 1.0) < 0.15,
					$"{model.All.Count} processes, first {first:0} ms, then {best:0.0} ms and {bytes / 1024} KB; busy {sum:0.00} + idle {model.Idle:0.00}; child {child.Facts.User}, {child.Facts.Level}, {child.Facts.Bits}, {child.Facts.About}, admin {child.Facts.Elevated}");
				Proc? svc = model.All.Values.FirstOrDefault(p => p.Services.Contains("DNS Client", StringComparison.OrdinalIgnoreCase));
				n.Check("services-in", svc != null, svc?.Services ?? "none");
				n.Check("care", ProcessActs.CareOf(self) == ProcessActs.Care.Never && ProcessActs.CareOf(child) == ProcessActs.Care.None && ProcessActs.CareOf(model.All.Values.First(p => p.Row.Name == "csrss.exe")) == ProcessActs.Care.Never && ProcessActs.CareOf(model.All.Values.First(p => p.Row.Pid == 4u)) == ProcessActs.Care.Never,
					"dwm " + ProcessActs.CareOf(model.All.Values.First(p => p.Row.Name == "dwm.exe")) + ", explorer " + (model.All.Values.FirstOrDefault(p => p.Row.Name == "explorer.exe") is Proc ex ? ProcessActs.CareOf(ex).ToString() : "-"));

				// what can be done to a process, on ours
				// (Windows holds a thread when it is next due to run: on a busy PC that is not at once)
				bool Held(bool want)
				{
					bool so = false;
					Until(() => { table.Refresh(); return so = table.Rows.First(r => r.Pid == ping.Pid).Suspended == want; }, 2000);
					return so;
				}
				sw.Restart();
				bool held1 = ProcessActs.Suspend(child, true), still = Held(true);
				long tookHold = sw.ElapsedMilliseconds;
				sw.Restart();
				bool on = ProcessActs.Suspend(child, false), goes = Held(false);
				n.Check("suspend", held1 && still && on && goes, $"held {held1}, seen as held {still} after {tookHold} ms; let go {on}, seen as running {goes} after {sw.ElapsedMilliseconds} ms");
				bool below = ProcessActs.SetPriority(child, 0x4000u);
				(ulong was, ulong all) = ProcessActs.Processors(child);
				bool cores = ProcessActs.SetProcessors(child, 1uL);
				n.Check("priority", below && ProcessActs.PriorityOf(child) == 0x4000u && cores && ProcessActs.Processors(child).Item1 == 1uL && was == all && all != 0uL && ProcessActs.Trim(child), $"processors {all:X}");
				HangDump.TestAllowedPid = (int)ping.Pid;
				string? dump = ProcessActs.Dump(child, false, out string error);
				n.Check("dump", dump != null && new FileInfo(dump).Length > 1000, dump == null ? error : new FileInfo(dump).Length / 1024 + " KB");
				HangDump.TestAllowedPid = 0;
				if (dump != null)
				{
					File.Delete(dump);
				}
				List<Proc> family = ProcessActs.Family(model.All.Values.First(p => p.Row.Pid == (uint)cmd.Id), model.All.Values).ToList();
				bool ended = family.Any(p => p.Row.Pid == ping.Pid) && family.Count >= 2 && family.All(p => ProcessActs.CareOf(p) == ProcessActs.Care.None) && family.Count(ProcessActs.End) >= 1;
				n.Check("end-family", ended && cmd.WaitForExit(3000), string.Join(", ", family.Select(p => p.Name + " " + ProcessActs.CareOf(p))));
			}
			table.Dispose();

			// who signed what
			sw.Restart();
			string shell = Signer.Of(win + @"\explorer.exe"), tool = Signer.Of(sys + "PING.EXE"), own = Signer.Of(Environment.ProcessPath!);
			n.Check("signer", shell.Contains("Microsoft") && tool.Contains("Microsoft") && own == "Not signed", $"{shell} / {tool} / {own}, {sw.ElapsedMilliseconds} ms");

			// connections
			sw.Restart();
			List<NetTable.Line> net = NetTable.Read();
			n.Check("connections", net.Any(l => l.LocalPort == port && l.State == "Listening" && l.Pid == (uint)Environment.ProcessId), net.Count + " lines, " + sw.ElapsedMilliseconds + " ms");
			sw.Restart();
			List<ServiceTable.Service> services = ServiceTable.Read();
			n.Check("services", services.Count > 100 && services.Any(s => s.Name == "Dnscache" && s.State == 4 && s.Pid != 0u && s.Title.Length > 0 && s.Path.Contains("svchost")), services.Count + ", " + services.Count(s => s.State == 4) + " running, " + sw.ElapsedMilliseconds + " ms; starts: " + string.Join(", ", services.GroupBy(s => s.Start).Select(g => g.Key + " " + g.Count())));
			List<UserSessions.Session> users = UserSessions.Read();
			sw.Restart();
			List<ServiceTable.Service> drivers = ServiceTable.Read(true);
			double allDrivers = sw.Elapsed.TotalMilliseconds;
			ServiceTable.Service? tcp = drivers.Find(d => d.Name.Equals("Tcpip", StringComparison.OrdinalIgnoreCase));
			n.Check("drivers", drivers.Count > 150 && drivers.All(d => d.Driver) && tcp is { State: 4 } && tcp.OfWindows && tcp.File.EndsWith("tcpip.sys", StringComparison.OrdinalIgnoreCase) && File.Exists(tcp.File),
				$"{drivers.Count} drivers, {drivers.Count(d => d.State == 4)} running, {drivers.Count(d => !d.OfWindows)} not of Windows, {drivers.Count(d => d.State == 4 && !File.Exists(d.File))} running without a file found; {allDrivers:0} ms");
			n.Check("files of services", ServiceTable.FileOf("\"C:\\a b\\c.exe\" -k x", "s", false) == @"C:\a b\c.exe" && ServiceTable.FileOf(@"C:\a b\c.exe -k x", "s", false) == @"C:\a b\c.exe"
				&& ServiceTable.FileOf("", "tdx", true).EndsWith(@"\System32\drivers\tdx.sys", StringComparison.OrdinalIgnoreCase) && ServiceTable.FileOf(@"\SystemRoot\System32\drivers\x.sys", "x", true).EndsWith(@":\Windows\System32\drivers\x.sys", StringComparison.OrdinalIgnoreCase)
				&& ServiceTable.FileOf(@"\??\C:\x\y.sys", "y", true) == @"C:\x\y.sys");
			n.Check("left alone", ServiceTable.Fixed(services.Find(s => s.Name == "RpcSs")!) != null && ServiceTable.Fixed(tcp!) != null && services.Count(s => ServiceTable.Fixed(s) == null) > 60, services.Count(s => ServiceTable.Fixed(s) == null) + " can be changed");
			ServiceTable.Service byHand = services.First(s => ServiceTable.Fixed(s) == null && s.Start == "By hand");
			n.Check("tests change nothing", ServiceTable.SetStart(byHand, ServiceTable.Starts.Off) != null && ServiceTable.Read().Find(s => s.Name == byHand.Name)!.Start == "By hand" && !ServiceTable.Before().ContainsKey(byHand.Name));
			n.Check("users", users.Any(u => u.Id == UserSessions.Mine && u.User.Length > 0), string.Join(", ", users.Select(u => u.Id + " " + u.StateName)));

			// the parts of the PC
			using (PcMeter pc = new PcMeter())
			{
				sw.Restart();
				pc.Read();
				double first = sw.Elapsed.TotalMilliseconds, best = double.MaxValue;
				for (int i = 0; i < 4; i++)
				{
					Thread.Sleep(400);
					sw.Restart();
					pc.Read();
					best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
				}
				n.Check("processor", pc.Cpu > 0.0 && pc.Cpu <= 1.0 && pc.Cores.Length == Environment.ProcessorCount && pc.Mhz > 500.0 && pc.BaseMhz > 500.0 && pc.CpuName.Length > 3 && pc.Logical == Environment.ProcessorCount && pc.Physical > 0 && pc.L3 > 0,
					$"{pc.CpuName}, virtual machines {pc.Virtual}, {pc.Cpu:0.00} (kernel {pc.Kernel:0.00}), {pc.Mhz:0} of {pc.BaseMhz:0} MHz, {pc.Physical}/{pc.Logical}, L1 {pc.L1} L2 {pc.L2} L3 {pc.L3}, first {first:0} ms, then {best:0.0} ms");
				n.Check("memory", pc.All > 0L && pc.Used < pc.All && Math.Abs(pc.All - pc.Used - pc.Standby - pc.Free) < pc.All * 0.03 && pc.Installed >= pc.All && pc.Committed <= pc.CommitLimit && pc.Sticks.Length > 0,
					$"all {pc.All / 1048576} used {pc.Used / 1048576} standby {pc.Standby / 1048576} free {pc.Free / 1048576} modified {pc.Modified / 1048576} MB; {pc.Sticks}");
				n.Check("disks", pc.Disks.Count > 0 && pc.Disks.All(d => d.Size > 0L && d.Name.Length > 0 && d.Busy >= 0.0 && d.Busy <= 1.0) && pc.Disks.Any(d => d.Letters.Contains("C:")), string.Join(" | ", pc.Disks.Select(d => $"{d.Number} {d.Name} {d.Kind} {d.Letters} {d.Size / 1000000000} GB {d.Busy:0.00} {d.AnswerMs:0.00} ms")));
				n.Check("wires", pc.Wires.Count > 0 && !pc.Wires.Any(w => NetCaps.IsFilter(w.Name)) && NetCaps.IsFilter("Ethernet-QoS Packet Scheduler-0000") && !NetCaps.IsFilter("Ethernet 2") && pc.Wires.All(w => w.Name.Length > 0 && w.DownRate >= 0.0), string.Join(" | ", pc.Wires.Select(w => $"{w.Name} {w.Kind} {w.Speed / 1000000}")));
				n.Check("graphics", pc.Gpu.Cards.Count > 0 && pc.Gpu.Cards.All(g => g.Name.Length > 0 && g.Memory > 0L && g.Used <= g.Memory && g.Busy >= 0.0 && g.Busy <= 1.0), string.Join(" | ", pc.Gpu.Cards.Select(g => $"{g.Name} {g.Memory / 1048576} MB used {g.Used / 1048576}, shared {g.SharedUsed / 1048576}, busy {g.Busy:0.00}, {g.Celsius:0} C, driver {g.Driver}, engines {string.Join(",", g.Engines.Keys)}")) + "; by process " + pc.Gpu.ByProcess.Count);
			}

			// live events: a program of ours writes a file, reads a key and talks to this process
			using (LiveEvents live = new LiveEvents())
			{
				int code = live.Start(false);
				if (code == 5)
				{
					n.Say("SKIP live: no administrator rights");
				}
				else
				{
					string made = Path.Combine(dir, "made by a test.txt");
					Task.Run(delegate
					{
						try { using TcpClient c = ear.AcceptTcpClient(); c.GetStream().Write(System.Text.Encoding.ASCII.GetBytes("HTTP/1.0 200 OK\r\nContent-Length: 2\r\n\r\nok")); Thread.Sleep(300); } catch { }
					});
					Thread.Sleep(300);
					List<string[]> names = Peer("objects");
					live.Know(names.Where(x => x.Length == 3).Select(x => (ulong.Parse(x[1], System.Globalization.NumberStyles.HexNumber), x[0] == "K", x[2])));
					Process doing = Quiet(sys + "cmd.exe", "/d /c echo hello> \"" + made + "\" & type \"" + dir + "\\not there.txt\" & reg.exe query \"HKCU\\Control Panel\\Mouse\" /v MouseSpeed & curl.exe -s http://127.0.0.1:" + port + "/ & del \"" + made + "\"");
					mine.Add(doing);
					Until(() => doing.HasExited, 12000);
					uint pid = (uint)doing.Id;
					Stopwatch late = Stopwatch.StartNew();
					double push = 0.0;
					bool ended = false;
					long seen = live.From;
					LiveEvent[] some = new LiveEvent[4096];
					while (!ended && late.ElapsedMilliseconds < 5000)
					{
						long t0 = Stopwatch.GetTimestamp();
						live.Push();
						push = Math.Max(push, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
						Rest(100);
						int k;
						while ((k = live.Copy(ref seen, some)) > 0)
						{
							ended |= some.Take(k).Any(e => e.Op == LiveOp.ProcessExit && e.Pid == pid);
							seen += k;
						}
					}
					n.Check("live-soon", ended && late.ElapsedMilliseconds < 1500, $"the end of the program was told {late.ElapsedMilliseconds} ms after it; asking for it took at most {push:0.0} ms");
					LiveEvent[] all = new LiveEvent[live.Next - live.From];
					long from = live.From;
					int got = 0;
					while (got < all.Length)
					{
						int k = live.Copy(ref from, all.AsSpan(got));
						if (k <= 0)
						{
							break;
						}
						got += k;
						from += k;
					}
					HashSet<uint> ours = new HashSet<uint> { pid };
					foreach (LiveEvent e in all.Take(got).Where(e => e.Op == LiveOp.ProcessStart && ours.Contains(e.Pid)))
					{
						ours.Add(e.Size);
					}
					List<LiveEvent> its = all.Take(got).Where(e => ours.Contains(e.Pid)).ToList();
					File.WriteAllLines(Path.Combine(outDir, "live.txt"), its.Select(e => $"{e.Pid}\t{LiveEvents.NameOf(e.Op)}\t{e.Path}\t{LiveEvents.Answer(e)}\t{LiveEvents.Detail(e)}\t{e.Took}"));
					n.Check("live-files", its.Any(e => e.Kind == EventKind.Files && made.Equals(e.Path, StringComparison.OrdinalIgnoreCase)) && its.Any(e => (e.Path ?? "").EndsWith("not there.txt", StringComparison.OrdinalIgnoreCase) && LiveEvents.Failed(e)), its.Count(e => e.Kind == EventKind.Files) + " of ours");
					n.Check("live-registry", its.Any(e => e.Kind == EventKind.Registry && (e.Path ?? "").Contains(@"Control Panel\Mouse", StringComparison.OrdinalIgnoreCase)), its.Count(e => e.Kind == EventKind.Registry) + " of ours; " + its.Where(e => e.Kind == EventKind.Registry).Select(e => e.Path).FirstOrDefault(p => (p ?? "").Contains("Mouse")));
					n.Check("live-network", its.Any(e => e.Kind == EventKind.Network && (e.Path ?? "").Contains(port.ToString())), string.Join(" | ", its.Where(e => e.Kind == EventKind.Network).Take(3).Select(e => LiveEvents.NameOf(e.Op) + " " + e.Path)));
					n.Check("live-programs", ours.Count >= 3 && its.Any(e => e.Op == LiveOp.ProcessExit), ours.Count + " processes");
					// (what System writes behind files that were closed long ago has no name anywhere)
					int unnamed = all.Take(got).Count(e => e.Kind is EventKind.Files or EventKind.Registry && e.Pid != 4u && string.IsNullOrEmpty(e.Path)), wide = all.Take(got).Count(e => e.Kind is EventKind.Files or EventKind.Registry && e.Pid != 4u);
					n.Check("live-names", unnamed < wide * 0.1, $"{all.Take(got).Count(e => e.Pid == 4u)} of System; {unnamed} of {wide} without a name; {got} events, lost {live.Lost}");
					static string Whose(uint id)
					{
						try { using Process p = Process.GetProcessById((int)id); return p.ProcessName; } catch (Exception) { return "a process that is gone"; }
					}
					if (unnamed >= wide * 0.05)
					{
						// (whose they are and what was asked: without it a failure tells nothing)
						foreach (var g in all.Take(got).Where(e => e.Kind is EventKind.Files or EventKind.Registry && e.Pid != 4u && string.IsNullOrEmpty(e.Path)).GroupBy(e => (e.Pid, e.Op)).OrderByDescending(g => g.Count()).Take(6))
						{
							n.Say($"     without a name: {g.Count()} x {LiveEvents.NameOf(g.Key.Op)} of {Whose(g.Key.Pid)}, {g.Select(e => e.Tid).Distinct().Count()} threads");
						}
					}
					using Process self = Process.GetCurrentProcess();
					TimeSpan c0 = self.TotalProcessorTime;
					long e0 = live.Next;
					sw.Restart();
					Rest(5000);
					self.Refresh();
					n.Say($"INFO live cost: {(self.TotalProcessorTime - c0).TotalMilliseconds / sw.Elapsed.TotalSeconds:0.0} ms a second at {(live.Next - e0) / sw.Elapsed.TotalSeconds:0} events a second");
				}
				live.Stop();
				n.Check("live-stopped", !live.Running);
			}
			using (NetMeter meter = new NetMeter { Wanted = true })
			{
				bool on = meter.Start();
				Until(() => false, 1500);
				n.Say("INFO network by process: " + (on ? meter.Take()?.Count + " programs" : "needs administrator rights"));
			}
		}
		finally
		{
			ear.Stop();
			foreach (Process p in mine)
			{
				try { if (!p.HasExited) { p.Kill(); } } catch { }
				p.Dispose();
			}
			try { Directory.Delete(dir, true); } catch { }
		}
		n.Say(n.Bad == 0 ? "ALL PASS" : n.Bad + " FAILED");
		return n.Bad == 0 ? 0 : 1;
	}

	private static int RunActivityWindow(string outDir, bool night)
	{
		Notes n = new Notes(Path.Combine(outDir, "activity-window.txt"));
		SettingsStore.DiagnosticsOverride = SettingsStore.Load();
		SettingsStore.DiagnosticsOverride.ActivityKept = "";
		ActivityWindow.QaForget();
		using Process own = Process.GetCurrentProcess();
		bool dark = ShellTheme.IsDark;
		Process child = Quiet(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\System32\cmd.exe", "/d /c ping.exe -n 120 127.0.0.1");
		try
		{
			{
				ShellTheme.ForceForTest(night);
				string look = night ? "dark" : "light";
				own.Refresh();
				long before = own.PrivateMemorySize64;
				Stopwatch sw = Stopwatch.StartNew();
				ActivityWindow w = new ActivityWindow("Programs") { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false };
				bool drawn = false;
				w.ContentRendered += delegate { drawn = true; };
				((Window)w).Show();
				Until(() => drawn, 5000);
				n.Say($"INFO {look}: window in {sw.Elapsed.TotalMilliseconds:0} ms");
				foreach (string name in ActivityWindow.QaPages)
				{
					sw.Restart();
					ActivityPage p = w.Open(name);
					double open = sw.Elapsed.TotalMilliseconds;
					w.UpdateLayout();
					double laid = sw.Elapsed.TotalMilliseconds;
					switch (name)
					{
						case "Programs":
							Until(() => ((ProgramsPage)p).QaRows > 3, 5000);
							break;
						case "Processes":
							Until(() => ((ProcessesPage)p).QaLines > 20, 5000);
							double list = sw.Elapsed.TotalMilliseconds;
							Until(() => ((ProcessesPage)p).QaWhole, 5000);
							n.Say($"INFO {look}: the list of processes after {list:0} ms, everything about them after {sw.Elapsed.TotalMilliseconds:0} ms");
							break;
						case "Performance":
							Until(() => ((PerformancePage)p).QaMeter != null, 5000);
							break;
						case "Find":
							w.Search("ntdll.dll");
							Until(() => ((FindPage)p).QaCount > 0, 15000);
							break;
						case "Live events":
							((LivePage)p).Begin();
							break;
					}
					double filled = sw.Elapsed.TotalMilliseconds;
					if (name == "Programs")
					{
						n.Say($"INFO {look}: the first programs {filled:0} ms after the window");
					}
					Until(() => false, night ? 1500 : 400);
					own.Refresh();
					TimeSpan c0 = own.TotalProcessorTime;
					long a0 = GC.GetTotalAllocatedBytes();
					if (night)
					{
						sw.Restart();
						Rest(3000);
						own.Refresh();
						n.Say($"INFO {name}: opened {open:0} ms, laid out {laid:0}, filled {filled:0}; then {(own.TotalProcessorTime - c0).TotalMilliseconds / sw.Elapsed.TotalSeconds:0} ms a second of processor, {(GC.GetTotalAllocatedBytes() - a0) / 1024.0 / sw.Elapsed.TotalSeconds:0} KB a second; +{(own.PrivateMemorySize64 - before) / 1048576} MB; {w.QaFoot}");
					}
					if (p is ProcessesPage all)
					{
						all.ShowPid((uint)child.Id);
						Until(() => all.QaDepth((uint)child.Id) >= 0, 3000);
						n.Check(look + " tree", all.QaDepth((uint)child.Id) >= 1 && all.QaText((uint)child.Id, ProcessesPage.C.Parent).Contains(Environment.ProcessId.ToString()), "depth " + all.QaDepth((uint)child.Id));
						SavePng(Shot(w), Path.Combine(outDir, $"{look} Processes list.png"));
						ProcessPane pane = all.QaPane;
						all.ShowPid((uint)Environment.ProcessId);
						foreach (ProcessPane.Tab t in Enum.GetValues<ProcessPane.Tab>())
						{
							pane.Choose(t);
							sw.Restart();
							Until(() => pane.QaRead(3).Length > 0 && !pane.QaRead(3).StartsWith("Reading"), 9000);
							double got = sw.Elapsed.TotalMilliseconds;
							Until(() => false, t is ProcessPane.Tab.Threads or ProcessPane.Tab.Graphs ? 2600 : 200);
							if (t != ProcessPane.Tab.Graphs)
							{
								n.Check($"{look} pane {t}", t == ProcessPane.Tab.Overview ? pane.QaRead(9).Contains("Win81Layer") : t == ProcessPane.Tab.Connections || pane.QaRows > 3, $"{got:0} ms, {pane.QaRows} rows");
							}
							SavePng(Shot(w), Path.Combine(outDir, $"{look} Processes {t}.png"));
						}
						ContextMenu? m = all.Menu();
						n.Check(look + " menu", m != null && m.Items.Count > 12, m?.Items.Count + " lines");
					}
					else if (p is PerformancePage perf)
					{
						n.Say("INFO " + perf.QaParts);
						foreach (string part in night ? new[] { "cpu", "memory", "disk0", "gpu0" } : new[] { "cpu" })
						{
							perf.Choose(part);
							Until(() => false, 250);
							SavePng(Shot(w), Path.Combine(outDir, $"{look} Performance {part}.png"));
						}
					}
					else
					{
						SavePng(Shot(w), Path.Combine(outDir, $"{look} {name}.png"));
					}
					if (p is LivePage live)
					{
						n.Say("INFO live: " + live.QaCount + " shown");
						if (live.QaCount > 0)
						{
							w.Search("ping");
							Until(() => false, 300);
							n.Check(look + " live filter", live.QaPull(1000).Split('\n').All(l => l.Length == 0 || l.Contains("ping", StringComparison.OrdinalIgnoreCase)), live.QaCount + " lines");
							w.Search("");
						}
						live.QaLive.Stop();
					}
				}
				w.Open("Programs");
				w.Width = 700.0;
				Until(() => false, 400);
				SavePng(Shot(w), Path.Combine(outDir, look + " narrow.png"));
				w.Confirm("ping.exe is asked about here, in a line that is long enough to need a second row in a narrow window.", "End", delegate { });
				w.Say("A few words at the bottom");
				Until(() => false, 200);
				SavePng(Shot(w), Path.Combine(outDir, look + " question.png"));
				w.Close();
				Until(() => false, 300);
				n.Check(look + " kept", SettingsStore.DiagnosticsOverride.ActivityKept.Contains("inside=1"), SettingsStore.DiagnosticsOverride.ActivityKept.Replace('\n', ' '));
				SettingsStore.DiagnosticsOverride.ActivityKept = "";
				ActivityWindow.QaForget();
				GC.Collect();
				GC.WaitForPendingFinalizers();
				own.Refresh();
				n.Say($"INFO {look}: after closing +{(own.PrivateMemorySize64 - before) / 1048576} MB");
			}
		}
		finally
		{
			ShellTheme.ForceForTest(dark);
			SettingsStore.DiagnosticsOverride = null;
			try { child.Kill(true); } catch { }
			child.Dispose();
		}
		n.Say(n.Bad == 0 ? "ALL PASS" : n.Bad + " FAILED");
		return n.Bad == 0 ? 0 : 1;
	}

	private static System.Windows.Media.Imaging.BitmapSource Shot(Window w)
	{
		w.UpdateLayout();
		FrameworkElement e = (FrameworkElement)w.Content;
		System.Windows.Media.Imaging.RenderTargetBitmap b = new System.Windows.Media.Imaging.RenderTargetBitmap((int)e.ActualWidth, (int)e.ActualHeight, 96, 96, PixelFormats.Pbgra32);
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(w.Background, null, new Rect(0, 0, e.ActualWidth, e.ActualHeight));
		}
		b.Render(v);
		b.Render(e);
		b.Freeze();
		return b;
	}
}
