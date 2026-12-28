#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// The faster start's pure pieces and forensics: the route out of Program.Main, BootTimeline, the UI stall watch, the hang dump
// (on a PING.EXE this test starts, by pid), the pin icon file, the lazy tile faces and the two waits that keep a shell from
// getting ahead of Explorer. The real order of the start can only be read from the BootTimeline block of a real restart.
internal static partial class BootCoverDiagnostics
{
	private static void StartChecks(System.Windows.Application app)
	{
		RouteChecks(app);
		TimelineChecks();
		StallChecks(app);
		HangDumpChecks();
		PinCacheChecks(app);
		FaceChecks(app);
		HazardChecks();
	}

	private static void RouteChecks(System.Windows.Application app)
	{
		bool table = Program.IsLeanMode(new[] { "--supervisor" })
			&& Program.IsLeanMode(new[] { "--leansupervisortest", "x" })
			&& !Program.IsLeanMode(Array.Empty<string>())
			&& !Program.IsLeanMode(new[] { "--autostart", "--managed" })
			&& !Program.IsLeanMode(new[] { "--autostart", "--managed", "--safe-mode" })
			&& !Program.IsLeanMode(new[] { "--watchdog", "1234" })
			&& !Program.IsLeanMode(new[] { "--bootcovertest", "x" })
			&& !Program.IsLeanMode(new[] { "--perfprobe", "x", "mem" })
			&& !Program.IsLeanMode(new[] { "--pchubtest", "x" })
			&& !Program.IsLeanMode(new[] { "--healed" });
		Check("route-table", table, "only --supervisor and its test skip App.Main");
		MethodInfo? entry = Assembly.GetEntryAssembly()?.EntryPoint;
		Check("route-entry-point", entry?.DeclaringType == typeof(Program), entry?.DeclaringType?.FullName ?? "(none)");
		int merged = 0;
		app.Dispatcher.Invoke(delegate
		{
			merged = app.Resources.MergedDictionaries.Count;
		});
		Check("route-other-modes-have-resources", merged == 2, $"this mode came through App.Main: {merged} merged dictionaries");
	}

	private static void TimelineChecks()
	{
		List<string> blocks = new List<string>();
		BootTimeline.TestSink = blocks.Add;
		try
		{
			BootTimeline.QaReset();
			BootTimeline.Mark("t-one");
			BootTimeline.Mark("t-two", 12L, 34L);
			Thread other = new Thread(() => BootTimeline.Mark("t-other-thread"));
			other.Start();
			other.Join();
			BootTimeline.Flush("first");
			bool first = blocks.Count == 1 && blocks[0].Contains("t-one") && blocks[0].Contains("t-two 12 34") && blocks[0].Contains("t-other-thread") && blocks[0].Contains("first");
			Check("timeline-flush", first, blocks.Count > 0 ? blocks[0].Replace(Environment.NewLine, " | ") : "no block");
			BootTimeline.Flush("nothing new");
			Check("timeline-no-empty-block", blocks.Count == 1);
			BootTimeline.Mark("t-three");
			BootTimeline.Flush("second");
			Check("timeline-only-new-marks", blocks.Count == 2 && blocks[1].Contains("t-three") && !blocks[1].Contains("t-one"));
			Stopwatch sw = Stopwatch.StartNew();
			for (int i = 0; i < 1000; i++)
			{
				BootTimeline.Mark("t-many");
			}
			long manyUs = sw.ElapsedTicks * 1000000L / Stopwatch.Frequency;
			BootTimeline.Flush("full");
			int lines = blocks[2].Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries).Count(l => l.Contains("t-many"));
			Check("timeline-capacity", lines == 124, $"{lines} of 1000 kept in the fixed table; 1000 marks took {manyUs} us");
			BootTimeline.TestSink = delegate
			{
				throw new IOException("log locked");
			};
			BootTimeline.QaReset();
			BootTimeline.Mark("t-locked");
			bool threw = false;
			try
			{
				BootTimeline.Flush("locked log");
			}
			catch
			{
				threw = true;
			}
			Check("timeline-no-throw", !threw, "a failing log does not reach the caller");
			blocks.Clear();
			BootTimeline.TestSink = blocks.Add;
			BootTimeline.QaReset();
			BootTimeline.Close("closed");
			BootTimeline.Mark("t-after-close");
			BootTimeline.Flush("after close");
			Check("timeline-closed", blocks.Count == 0, "a mark after the last flush is dropped at its first line");
			BootTimeline.QaReset();
			string cpu = BootTimeline.ThreadCpuBlock();
			Check("timeline-thread-cpu", cpu.Contains("live threads") && cpu.Contains("exited threads") && cpu.Contains("private ") && cpu.Contains("methods JIT compiled ") && cpu.Contains("BootCoverTest"), cpu.Split('\n')[0].Trim());
			Check("timeline-uptime", BootTimeline.UptimeMs > 0L && BootTimeline.UptimeMs < 600000L, BootTimeline.UptimeMs + " ms since the process was created");
		}
		catch (Exception ex)
		{
			Check("timeline-no-exception", false, ex.ToString());
		}
		finally
		{
			BootTimeline.TestSink = null;
		}
	}

	private static void StallChecks(System.Windows.Application app)
	{
		bool table = !UiStallWatch.IsStall(3000L, 1000)
			&& UiStallWatch.IsStall(3001L, 1000)
			&& !UiStallWatch.IsStall(5000L, 3000)
			&& UiStallWatch.IsStall(5001L, 3000)
			&& !UiStallWatch.IsStall(7000L, 5000)
			&& UiStallWatch.IsStall(7001L, 5000)
			&& !UiStallWatch.IsStall(0L, 1000);
		Check("stall-table", table, "silence past the clock's interval + 2 s, in every clock mode");
		List<string> lines = new List<string>();
		DispatcherTimer? clock = null;
		try
		{
			UiStallWatch.TestSink = delegate(string line)
			{
				lock (lines)
				{
					lines.Add(line);
				}
			};
			UiStallWatch.TestPollMs = 100;
			app.Dispatcher.Invoke(delegate
			{
				UiStallWatch.Start(app.Dispatcher);
				clock = new DispatcherTimer(DispatcherPriority.Background)
				{
					Interval = TimeSpan.FromMilliseconds(200L)
				};
				clock.Tick += delegate
				{
					UiStallWatch.NoteTick(200);
				};
				clock.Start();
			});
			Thread.Sleep(1000);
			int beforeStall;
			lock (lines)
			{
				beforeStall = lines.Count;
			}
			Check("stall-quiet-while-ticking", beforeStall == 0, beforeStall + " lines in 1 s of normal ticks");
			Stopwatch sw = Stopwatch.StartNew();
			app.Dispatcher.BeginInvoke(DispatcherPriority.Normal, (Action)delegate
			{
				UiStallWatch.Mark("test-mark");
				Thread.Sleep(3000);
			});
			Thread.Sleep(4500);
			string[] got;
			lock (lines)
			{
				got = lines.ToArray();
			}
			bool started = got.Length >= 1 && got[0].StartsWith("[stall] UI thread silent since ", StringComparison.Ordinal) && got[0].Contains("test-mark");
			bool over = got.Length == 2 && got[1].StartsWith("[stall] over after ", StringComparison.Ordinal) && got[1].Contains("test-mark");
			Check("stall-real-start", started, got.Length > 0 ? got[0] : "no line");
			Check("stall-real-end", over, got.Length > 1 ? got[1] : "no line");
			Check("stall-op-named", got.Length > 0 && !got[0].Contains("(no operation)"), "the dispatcher hook named the operation");
		}
		catch (Exception ex)
		{
			Check("stall-no-exception", false, ex.ToString());
		}
		finally
		{
			app.Dispatcher.Invoke(delegate
			{
				clock?.Stop();
			});
			UiStallWatch.QaStop();
			UiStallWatch.TestSink = null;
			UiStallWatch.TestPollMs = 0;
		}
	}

	private static void HangDumpChecks()
	{
		HangDump.Monitor m = new HangDump.Monitor();
		bool table = !m.Sample(0L, 0, 0L, false)             // no heartbeat yet: not armed
			&& !m.Sample(0L, 0, 60000L, false)               // a shell that is still starting is left alone
			&& !m.Sample(100L, 7, 100000L, false)            // the stamp OnStartup leaves: not armed
			&& !m.Sample(100L, 7, 130000L, false)            // that alone, however long: the clock has not ticked yet
			&& !m.Sample(110L, 7, 131000L, false)            // the first tick arms
			&& !m.Sample(110L, 7, 143000L, false)            // 12 s exactly: not yet
			&& !m.Sample(110L, 7, 143001L, true)             // past 12 s but the session is ending
			&& m.Sample(110L, 7, 143002L, false)             // past 12 s: one dump
			&& !m.Sample(110L, 7, 150000L, false)            // and no second one for this incident
			&& !m.Sample(200L, 7, 151000L, false)            // the beat moved again: armed again
			&& !m.Sample(200L, 7, 163000L, false)
			&& m.Sample(200L, 7, 163001L, false);
		Check("hang-monitor-table", table, "armed by the second advance of a shell's beat, past 12 s, once per incident, not during a session end");
		bool newShell = !m.Sample(50L, 8, 170000L, false)    // another pid: its first stamp arms nothing
			&& !m.Sample(50L, 8, 200000L, false);
		Check("hang-monitor-new-pid", newShell, "a restarted shell starts over, also when the sample missed the moment with no shell");
		bool clockBack = !m.Sample(60L, 8, 201000L, false)   // ticking
			&& !m.Sample(40L, 8, 205000L, false)             // the clock was set back: a smaller value is still an advance
			&& !m.Sample(45L, 8, 209000L, false)
			&& !m.Sample(45L, 8, 221000L, false);            // and the time since then is what counts
		Check("hang-monitor-clock-back", clockBack, "a healthy shell whose clock stepped back is not stale");
		string dir = Path.Combine(_outDir, "hangdumps");
		Directory.CreateDirectory(dir);
		HangDump.TestDir = dir;
		string oldHeap = Path.Combine(dir, "hang-heap.dmp");
		File.WriteAllText(oldHeap, "old");
		DateTime written = DateTime.UtcNow.AddDays(-3.5);
		File.SetLastWriteTimeUtc(oldHeap, written);
		bool keptYoung = !HangDump.PruneOldHeapDump(written.AddDays(2.9)) && File.Exists(oldHeap);
		bool prunedOld = HangDump.PruneOldHeapDump(DateTime.UtcNow) && !File.Exists(oldHeap);
		bool nothingThere = !HangDump.PruneOldHeapDump(DateTime.UtcNow);
		Check("hang-heap-pruned", keptYoung && prunedOld && nothingThere, $"under 3 days kept={keptYoung}, over 3 days deleted={prunedOld}, nothing there is fine={nothingThere}");
		string realDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer");
		HangDump.TestDir = null;
		Check("hang-dir-outside-the-tree", !HangDump.Dir.StartsWith(realDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), HangDump.Dir.Replace(Environment.UserName, "<user>", StringComparison.OrdinalIgnoreCase));
		HangDump.TestDir = dir;
		Process? child = null;
		try
		{
			string own = Path.Combine(dir, "refused.dmp");
			HangDump.TestAllowedPid = 0;
			bool refused = !HangDump.Write(Environment.ProcessId, own, HangDump.StacksType, out _, out string why) && !File.Exists(own);
			Check("hang-refuses-other-pid", refused, why);
			string ping = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "PING.EXE");
			child = Process.Start(new ProcessStartInfo(ping, "-n 30 127.0.0.1")
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true
			});
			if (child == null)
			{
				Check("hang-child-started", false);
				return;
			}
			lock (Children)
			{
				Children.Add(child);
			}
			HangDump.TestAllowedPid = child.Id;
			Thread.Sleep(300);
			string stacks = Path.Combine(dir, "manual-stacks.dmp");
			bool ok1 = HangDump.Write(child.Id, stacks, HangDump.StacksType, out long ms1, out string e1);
			string heap = Path.Combine(dir, "manual-heap.dmp");
			bool ok2 = HangDump.Write(child.Id, heap, HangDump.HeapType, out long ms2, out string e2);
			long s1 = ok1 ? new FileInfo(stacks).Length : 0L;
			long s2 = ok2 ? new FileInfo(heap).Length : 0L;
			Check("hang-stacks-dump", ok1 && s1 > 2048L && s1 < 64L * 1048576L && IsMiniDump(stacks), $"{s1} bytes in {ms1} ms {e1}");
			Check("hang-heap-dump", ok2 && s2 > s1 && IsMiniDump(heap), $"{s2} bytes in {ms2} ms {e2}");
			Check("hang-no-temp-left", !Directory.EnumerateFiles(dir, "*.tmp").Any());
			// The whole incident as the supervisor runs it: stacks now, the heap 6 s later while it is still stuck, one at a time.
			bool asked = false;
			Stopwatch sw = Stopwatch.StartNew();
			bool began = HangDump.Begin(child.Id, delegate
			{
				asked = true;
				return true;
			});
			bool second = HangDump.Begin(child.Id, () => false);
			string flowHeap = Path.Combine(dir, "hang-heap.dmp");
			while (!File.Exists(flowHeap) && sw.ElapsedMilliseconds < 15000L)
			{
				Thread.Sleep(100);
			}
			Check("hang-incident-flow", began && !second && asked && File.Exists(Path.Combine(dir, "hang-stacks.dmp")) && File.Exists(flowHeap), $"both files in {sw.ElapsedMilliseconds} ms; a second call while busy refused");
			Note($"hang dump of PING.EXE pid {child.Id}: stacks {s1} bytes {ms1} ms, heap {s2} bytes {ms2} ms, folder {dir}");
			Thread.Sleep(200);
			began = HangDump.Begin(child.Id, delegate
			{
				return false;
			});
			Check("hang-begin-free-again", began, "the busy flag is released when a dump has returned");
			Thread.Sleep(6500);
		}
		catch (Exception ex)
		{
			Check("hang-no-exception", false, ex.ToString());
		}
		finally
		{
			HangDump.TestAllowedPid = 0;
			HangDump.TestDir = null;
			try
			{
				if (child != null && !child.HasExited)
				{
					child.Kill();
				}
			}
			catch
			{
			}
		}
	}

	private static bool IsMiniDump(string path)
	{
		using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
		byte[] head = new byte[4];
		return fs.Read(head, 0, 4) == 4 && head[0] == (byte)'M' && head[1] == (byte)'D' && head[2] == (byte)'M' && head[3] == (byte)'P';
	}

	private static BitmapSource FixtureIcon(int px)
	{
		byte[] pixels = new byte[px * px * 4];
		for (int y = 0; y < px; y++)
		{
			for (int x = 0; x < px; x++)
			{
				int o = (y * px + x) * 4;
				pixels[o] = (byte)(x * 255 / px);
				pixels[o + 1] = (byte)(y * 255 / px);
				pixels[o + 2] = 200;
				pixels[o + 3] = 255;
			}
		}
		BitmapSource b = BitmapSource.Create(px, px, 96.0, 96.0, PixelFormats.Pbgra32, null, pixels, px * 4);
		b.Freeze();
		return b;
	}

	private static void PinCacheChecks(System.Windows.Application app)
	{
		try
		{
			string dir = Path.Combine(_outDir, "pinfix");
			Directory.CreateDirectory(dir);
			string exe = Path.Combine(dir, "fixture.exe");
			File.WriteAllText(exe, "fixture");
			PinnedApp pin = new PinnedApp { Name = "Fixture", ExePath = exe, LaunchPath = exe };
			PinnedApp big = new PinnedApp { Name = "Wide", ExePath = exe, LaunchPath = exe + "2" };
			PinnedApp none = new PinnedApp { Name = "NoIcon", LaunchPath = Path.Combine(dir, "missing.exe") };
			List<PinnedApp> pins = new List<PinnedApp> { pin, big, none };
			PinIconCache.QaReset();
			string file = PinIconCache.FilePath;
			Check("pin-cache-under-test-folder", file.StartsWith(_outDir, StringComparison.OrdinalIgnoreCase), file);
			PinIconCache.NoteReal(pin, FixtureIcon(256));
			PinIconCache.NoteReal(big, FixtureIcon(32));
			bool wrote = PinIconCache.WriteIfChanged(pins);
			bool wroteAgain = PinIconCache.WriteIfChanged(pins);
			Check("pin-cache-write-once", wrote && !wroteAgain && File.Exists(file), $"{new FileInfo(file).Length} bytes; the second write found nothing to change");
			Dictionary<string, PinIconCache.Entry>? read = PinIconCache.ReadFile(file, PinIconCache.Header());
			Check("pin-cache-letter-tiles-kept-out", read != null && read.Count == 2 && !read.ContainsKey(PinIconCache.KeyOf(none)), $"{read?.Count} entries of 3 pins");
			PinIconCache.QaReset();
			ImageSource? hit = PinIconCache.TryGet(pin);
			ImageSource? small = PinIconCache.TryGet(big);
			Check("pin-cache-hit", hit is BitmapSource { IsFrozen: true, PixelWidth: 48, PixelHeight: 48 } && small is BitmapSource { PixelWidth: 32 } && PinIconCache.Hits == 2, $"hits {PinIconCache.Hits}");
			Check("pin-cache-miss", PinIconCache.TryGet(none) == null && PinIconCache.Misses == 1, "a pin that is not in the file");
			PinIconCache.Retire();
			Check("pin-cache-retired", PinIconCache.TryGet(pin) == null, "after the first Activate every pin gets a real icon");
			File.SetLastWriteTimeUtc(exe, File.GetLastWriteTimeUtc(exe).AddMinutes(-5.0));
			PinIconCache.QaReset();
			Check("pin-cache-stale-source", PinIconCache.TryGet(pin) == null && PinIconCache.Misses == 1, "the program file changed: no hit");
			PinIconCache.QaReset();
			PinIconCache.NoteReal(pin, FixtureIcon(64));
			PinIconCache.WriteIfChanged(pins);
			byte[] good = File.ReadAllBytes(file);
			Check("pin-cache-wrong-header", PinIconCache.ReadFile(file, "another build") == null && PinIconCache.ReadFile(file, PinIconCache.Header()) != null, "another build or setting: no cache");
			File.WriteAllBytes(file, good.Take(good.Length / 2).ToArray());
			Check("pin-cache-truncated", PinIconCache.ReadFile(file, PinIconCache.Header()) == null);
			File.WriteAllBytes(file, new byte[4096]);
			Check("pin-cache-garbage", PinIconCache.ReadFile(file, PinIconCache.Header()) == null);
			File.WriteAllBytes(file, good);
			PinCacheCompare(app);
			PinSizeCompare(app);
			PinIconCache.QaReset();
			File.Delete(file);
		}
		catch (Exception ex)
		{
			Check("pin-cache-no-exception", false, ex.ToString());
		}
	}

	// The picture check: the real pins as the bar draws them (24 DIP, high quality scaling), from the real icon above and from
	// what the file would hold below, 100% and 150%. Saved for a human eye; the number is the mean colour difference.
	private static void PinCacheCompare(System.Windows.Application app)
	{
		app.Dispatcher.Invoke(delegate
		{
			List<PinnedApp> pins = TaskbarPins.Load();
			PinIconCache.Retire();   // real icons, not the file
			foreach (double scale in new[] { 1.0, 1.5 })
			{
				int cell = (int)(32 * scale);
				int icon = (int)(24 * scale);
				int n = Math.Min(pins.Count, 20);
				if (n == 0)
				{
					return;
				}
				int w = cell * n;
				DrawingVisual top = new DrawingVisual();
				DrawingVisual bottom = new DrawingVisual();
				RenderOptions.SetBitmapScalingMode(top, BitmapScalingMode.HighQuality);
				RenderOptions.SetBitmapScalingMode(bottom, BitmapScalingMode.HighQuality);
				using (DrawingContext a = top.RenderOpen())
				using (DrawingContext b = bottom.RenderOpen())
				{
					a.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, cell));
					b.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, cell));
					for (int i = 0; i < n; i++)
					{
						ImageSource real = TaskbarWindow.QaPinIcon(pins[i], out _);
						if (real is not BitmapSource src)
						{
							continue;
						}
						PinIconCache.Entry? e = PinIconCache.Encode(src, "");
						if (e == null)
						{
							continue;
						}
						BitmapSource cached = BitmapSource.Create(e.Width, e.Height, 96.0, 96.0, PixelFormats.Pbgra32, null, e.Pixels, e.Width * 4);
						Rect box = Fit(src.PixelWidth, src.PixelHeight, i * cell + (cell - icon) / 2, (cell - icon) / 2, icon);
						a.DrawImage(src, box);
						b.DrawImage(cached, box);
					}
				}
				byte[] pa = RenderPixels(top, w, cell);
				byte[] pb = RenderPixels(bottom, w, cell);
				long sum = 0L;
				for (int i = 0; i < pa.Length; i++)
				{
					sum += Math.Abs(pa[i] - pb[i]);
				}
				double mean = (double)sum / pa.Length;
				Check(FormattableString.Invariant($"pin-cache-looks-the-same-{scale:0.0}"), mean < 6.0, FormattableString.Invariant($"{n} pins at {icon} px: mean difference {mean:0.00} of 255 per channel"));
				byte[] both = new byte[pa.Length * 2];
				Buffer.BlockCopy(pa, 0, both, 0, pa.Length);
				Buffer.BlockCopy(pb, 0, both, pa.Length, pb.Length);
				SavePbgraPng(both, w, cell * 2, Path.Combine(_outDir, FormattableString.Invariant($"pin-cache-compare-{scale:0.0}.png")));
			}
		});
	}

	// The pins as the bar draws them from the 256 px frame above and from the 64 px one it now asks for, 100% and 150%. Saved for
	// a human eye; the number is the mean colour difference.
	private static void PinSizeCompare(System.Windows.Application app)
	{
		app.Dispatcher.Invoke(delegate
		{
			List<PinnedApp> pins = TaskbarPins.Load();
			int n = Math.Min(pins.Count, 20);
			if (n == 0)
			{
				return;
			}
			foreach (double scale in new[] { 1.0, 1.5 })
			{
				int cell = (int)(32 * scale);
				int icon = (int)(24 * scale);
				int w = cell * n;
				DrawingVisual top = new DrawingVisual();
				DrawingVisual bottom = new DrawingVisual();
				RenderOptions.SetBitmapScalingMode(top, BitmapScalingMode.HighQuality);
				RenderOptions.SetBitmapScalingMode(bottom, BitmapScalingMode.HighQuality);
				using (DrawingContext a = top.RenderOpen())
				using (DrawingContext b = bottom.RenderOpen())
				{
					a.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, cell));
					b.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, cell));
					for (int i = 0; i < n; i++)
					{
						if (TaskbarWindow.QaPinIconAt(pins[i], 256) is BitmapSource big)
						{
							a.DrawImage(big, Fit(big.PixelWidth, big.PixelHeight, i * cell + (cell - icon) / 2, (cell - icon) / 2, icon));
						}
						if (TaskbarWindow.QaPinIconAt(pins[i], 64) is BitmapSource small)
						{
							b.DrawImage(small, Fit(small.PixelWidth, small.PixelHeight, i * cell + (cell - icon) / 2, (cell - icon) / 2, icon));
						}
					}
				}
				byte[] pa = RenderPixels(top, w, cell);
				byte[] pb = RenderPixels(bottom, w, cell);
				long sum = 0L;
				for (int i = 0; i < pa.Length; i++)
				{
					sum += Math.Abs(pa[i] - pb[i]);
				}
				double mean = (double)sum / pa.Length;
				Check(FormattableString.Invariant($"pin-size-looks-the-same-{scale:0.0}"), mean < 6.0, FormattableString.Invariant($"{n} pins at {icon} px: mean difference {mean:0.00} of 255 per channel"));
				byte[] both = new byte[pa.Length * 2];
				Buffer.BlockCopy(pa, 0, both, 0, pa.Length);
				Buffer.BlockCopy(pb, 0, both, pa.Length, pb.Length);
				SavePbgraPng(both, w, cell * 2, Path.Combine(_outDir, FormattableString.Invariant($"pin-size-compare-{scale:0.0}.png")));
			}
		});
	}

	private static Rect Fit(int w, int h, int x, int y, int box)
	{
		double f = (double)box / Math.Max(w, h);
		double dw = w * f;
		double dh = h * f;
		return new Rect(x + (box - dw) / 2.0, y + (box - dh) / 2.0, dw, dh);
	}

	private static byte[] RenderPixels(Visual v, int w, int h)
	{
		RenderTargetBitmap rtb = new RenderTargetBitmap(w, h, 96.0, 96.0, PixelFormats.Pbgra32);
		rtb.Render(v);
		byte[] px = new byte[w * h * 4];
		rtb.CopyPixels(px, w * 4, 0);
		return px;
	}

	private static void FaceChecks(System.Windows.Application app)
	{
		try
		{
			TileVm? held = null;
			Brush? before = null;
			long createMs = 0L;
			app.Dispatcher.Invoke(delegate
			{
				LiveTiles.HoldFaces(true);
				Stopwatch sw = Stopwatch.StartNew();
				held = LiveTiles.Create(LiveKind.Desktop);
				createMs = sw.ElapsedMilliseconds;
				before = held.Entry.TileBrush;
			});
			Thread.Sleep(500);
			Brush? stillHeld = null;
			app.Dispatcher.Invoke(delegate
			{
				stillHeld = held!.Entry.TileBrush;
			});
			Check("face-held-while-deferred", before is SolidColorBrush && ReferenceEquals(before, stillHeld), "no decode while Metro's visuals are deferred");
			Check("face-create-does-not-decode", createMs < 100L, createMs + " ms for the tile, the picture comes later");
			app.Dispatcher.Invoke(delegate
			{
				LiveTiles.HoldFaces(false);
			});
			Stopwatch wait = Stopwatch.StartNew();
			Brush? landed = null;
			while (wait.ElapsedMilliseconds < 8000L)
			{
				Thread.Sleep(100);
				app.Dispatcher.Invoke(delegate
				{
					landed = held!.Entry.TileBrush;
				});
				if (!ReferenceEquals(landed, before))
				{
					break;
				}
			}
			// In this diagnostics mode the wallpaper may be gone or unreadable: then the plain brush stays, and that is the right result.
			bool wallpaper = !string.IsNullOrEmpty(TaskbarTheme.WallpaperPath()) && File.Exists(TaskbarTheme.WallpaperPath());
			Check("face-lands-after-release", !wallpaper || landed is ImageBrush, $"wallpaper file: {wallpaper}, brush: {landed?.GetType().Name} after {wait.ElapsedMilliseconds} ms");
		}
		catch (Exception ex)
		{
			Check("face-no-exception", false, ex.ToString());
		}
	}

	private static void HazardChecks()
	{
		int slept = 0;
		bool now = TrayHostService.WaitForExplorerTray(() => true, ms => slept += ms);
		Check("explorer-tray-found-at-once", now && slept == 0);
		slept = 0;
		int calls = 0;
		bool later = TrayHostService.WaitForExplorerTray(() => ++calls > 3, ms => slept += ms);
		Check("explorer-tray-found-later", later && slept == 300, slept + " ms waited");
		slept = 0;
		bool never = TrayHostService.WaitForExplorerTray(() => false, ms => slept += ms);
		Check("explorer-tray-bounded", !never && slept == TrayHostService.ExplorerTrayWaitMs, slept + " ms, then the host is created anyway");
		Check("explorer-bar-filled-first", !AppBar.MayTake(-1L, 0L) && !AppBar.MayTake(-1L, AppBar.ContentBoundMs - 1L) && AppBar.MayTake(-1L, AppBar.ContentBoundMs) && !AppBar.MayTake(0L, 1500L) && AppBar.MayTake(AppBar.ContentSettleMs, 1500L), "Windows' own taskbar is left alone until it has its content, or for " + AppBar.ContentBoundMs + " ms");
		Check("explorer-down-grace", ShellSupervisor.WithinStartupGrace(0L) && ShellSupervisor.WithinStartupGrace(29999L) && !ShellSupervisor.WithinStartupGrace(30000L), "Explorer's absence does not count in the first 30 s of the shell");
		System.Windows.Forms.Screen[] screens = System.Windows.Forms.Screen.AllScreens;
		Check("primary-bar-first", TaskbarManager.InBarOrder(screens).First().Primary, screens.Length + " monitor(s)");
	}
}
