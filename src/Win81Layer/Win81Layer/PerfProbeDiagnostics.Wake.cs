#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// What the eye would meet when our windows give the graphics card back and take it again, and how long things take to open.
// A window outside every screen is not drawn at all, so here they stand where windows stand, kept from being shown: Windows calls
// that cloaked. Nothing of them is seen and the mouse does not meet them.
internal static partial class PerfProbeDiagnostics
{
	private static bool _keepSeen;

	private static void Cloaked(Window w)
	{
		int on = 1;
		if (DwmSetWindowAttribute(new WindowInteropHelper(w).EnsureHandle(), 13, ref on, sizeof(int)) != 0)
		{
			throw new InvalidOperationException("the window could not be kept from being shown");
		}
	}

	private static MethodInfo? _complete;

	private static object? _context;

	// What was asked for has been drawn, by the render thread too.
	private static void Drawn(Window w)
	{
		w.UpdateLayout();
		Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Loaded, (Action)delegate { });
		Type context = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext")!;
		_complete ??= context.GetMethod("CompleteRender", BindingFlags.Instance | BindingFlags.NonPublic);
		_context ??= context.GetMethod("From", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { Dispatcher.CurrentDispatcher });
		_complete!.Invoke(_context, null);
	}

	private static MouseWheelEventArgs Wheel(RoutedEvent what, int by) => new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, by) { RoutedEvent = what };

	// ----- how long until it is drawn

	// beside: a file window that is in use stays open, so our large windows have the graphics card the whole time.
	private static async Task KeepOpens(KeepWorld w, int rounds, bool beside, Action<string> say)
	{
		_keepSeen = true;
		FilesWindow? near = beside ? Off(w, new FilesWindow(w.Windows), 1100.0, 700.0) : null;
		Win7StartMenu m = w.S.Win7!;
		Cloaked(m);
		(m.Left, m.Top) = (160.0, 60.0);
		QuickSearchWindow q = new QuickSearchWindow { Left = 160.0, Top = 60.0, ShowActivated = false };
		NoActivate(q);
		Cloaked(q);
		await Delay(2500);
		(string Name, Func<Window> Open, Func<Window, Task> Close)[] all =
		{
			("start", () => { m.ShowMenu("keep"); return m; }, x => { m.Dismiss("keep", instant: true); return Task.CompletedTask; }),
			("files", () => Off(w, new FilesWindow(w.Programs), 1100.0, 700.0), x => { x.Close(); return Task.CompletedTask; }),
			("find", () => { q.QaEnter(160, 60, null); q.Show(); return q; }, async x => { q.Leave(); for (int i = 0; i < 60 && q.IsVisible; i++) { await Delay(20); } }),
			("act", () => Off(w, new ActivityWindow("Programs"), 1100.0, 700.0), x => { x.Close(); return Task.CompletedTask; })
		};
		Dictionary<string, List<double>> took = all.ToDictionary(a => a.Name, _ => new List<double>());
		int held = 0;
		for (int i = 0; i < rounds; i++)
		{
			foreach ((string name, Func<Window> open, Func<Window, Task> close) in all)
			{
				near?.RaiseEvent(Wheel(UIElement.PreviewMouseWheelEvent, 0));
				await Delay(300);
				held += RenderDevice.Held ? 1 : 0;
				long t = Stopwatch.GetTimestamp();
				Window x = open();
				Drawn(x);
				took[name].Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
				await Delay(500);
				await close(x);
				await Delay(250);
			}
		}
		near?.Close();
		foreach ((string name, List<double> ms) in took)
		{
			double[] later = ms.Skip(1).OrderBy(v => v).ToArray();
			say(FormattableString.Invariant($"opens {name,-6} first {ms[0]:0.0}, then {later[later.Length / 2]:0.0} ms in the middle, {later[0]:0.0} to {later[^1]:0.0}"));
		}
		say($"the card was held before {held} of {rounds * all.Length} openings");
		Report["opens"] = took;
	}

	// ----- to the processor and back

	// Looks at a window all the time from another thread: is there a moment in which it shows neither what it showed nor what it will show?
	private sealed class KeepWatch
	{
		private const int Step = 8;

		private readonly Thread _looks;

		private volatile bool _on = true;

		private readonly List<(long At, byte[] Dots)> _all = new List<(long, byte[])>();

		private readonly long _from = Stopwatch.GetTimestamp();

		internal KeepWatch(nint window)
		{
			_looks = new Thread(() =>
			{
				while (_on)
				{
					_all.Add((Stopwatch.GetTimestamp(), Look(window)));
				}
			}) { IsBackground = true };
			_looks.Start();
		}

		internal static unsafe byte[] Look(nint window)
		{
			using System.Drawing.Bitmap b = new System.Drawing.Bitmap(1598, 917, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
			using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b))
			{
				nint dc = g.GetHdc();
				PrintWindow(window, dc, 2u);
				g.ReleaseHdc(dc);
			}
			BitmapData d = b.LockBits(new System.Drawing.Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
			byte[] dots = new byte[(b.Width / Step) * (b.Height / Step) * 3];
			int n = 0;
			for (int y = 0; y < b.Height / Step; y++)
			{
				byte* p = (byte*)d.Scan0 + (y * Step + 3) * d.Stride;
				for (int x = 0; x < b.Width / Step; x++, n += 3)
				{
					(dots[n], dots[n + 1], dots[n + 2]) = (p[x * Step * 4 + 12], p[x * Step * 4 + 13], p[x * Step * 4 + 14]);
				}
			}
			b.UnlockBits(d);
			return dots;
		}

		// How many of a hundred points are another colour, and by how much the largest.
		internal static (double Share, int Most) Other(byte[] a, byte[] b, int than = 16)
		{
			int other = 0, most = 0;
			for (int i = 0; i < a.Length; i += 3)
			{
				int by = Math.Max(Math.Abs(a[i] - b[i]), Math.Max(Math.Abs(a[i + 1] - b[i + 1]), Math.Abs(a[i + 2] - b[i + 2])));
				other += by > than ? 1 : 0;
				most = Math.Max(most, by);
			}
			return (other * 300.0 / a.Length, most);
		}

		internal string Told(byte[] before, byte[] after)
		{
			_on = false;
			_looks.Join(1000);
			double Far(byte[] d) => Math.Min(Other(d, before).Share, Other(d, after).Share);
			(long At, byte[] Dots)[] strange = _all.Where(a => Far(a.Dots) > 1.0).ToArray();
			double gap = _all.Zip(_all.Skip(1), (a, b) => Stopwatch.GetElapsedTime(a.At, b.At).TotalMilliseconds).DefaultIfEmpty().Max();
			(double share, int most) = Other(before, after);
			return FormattableString.Invariant($"looked {_all.Count} times (at most {gap:0} ms apart), strange {strange.Length}") + (strange.Length == 0 ? "" : FormattableString.Invariant($" (from {Stopwatch.GetElapsedTime(_from, strange[0].At).TotalMilliseconds:0} to {Stopwatch.GetElapsedTime(_from, strange[^1].At).TotalMilliseconds:0} ms, at most {strange.Max(s => Far(s.Dots)):0} of 100 points, light {strange.Max(s => s.Dots.Average(v => (double)v)):0})")) + FormattableString.Invariant($", before and after differ in {share:0.00} of 100 points, at most by {most}, light {before.Average(v => (double)v):0} and {after.Average(v => (double)v):0}");
		}

		// While something moves in it: when the first movement is seen, and for how long it then stands still at most.
		internal string Moved()
		{
			_on = false;
			_looks.Join(1000);
			List<double> at = new List<double>();
			for (int i = 1; i < _all.Count; i++)
			{
				if (Other(_all[i - 1].Dots, _all[i].Dots).Share > 0.3)
				{
					at.Add(Stopwatch.GetElapsedTime(_from, _all[i].At).TotalMilliseconds);
				}
			}
			double[] still = at.Zip(at.Skip(1), (a, b) => b - a).OrderByDescending(v => v).ToArray();
			return at.Count < 3 ? "nothing seen to move" : FormattableString.Invariant($"seen: the first movement after {at[0]:0} ms, {at.Count} of {_all.Count} looks with a new picture, still at most {still[0]:0}, then {still[1]:0} ms");
		}
	}

	// A file window that gives the graphics card back while nobody uses it and takes it again with the first touch, again and again:
	// what is seen meanwhile, how long the first picture on the card takes, and whether anything stays of each time.
	private static async Task KeepWake(KeepWorld w, int rounds, double wait, bool natural, Action<string> say)
	{
		_keepSeen = true;
		FilesWindow f = Off(w, new FilesWindow(w.System32), 1598.0, 917.0);
		nint h = new WindowInteropHelper(f).Handle;
		for (int i = 0; i < 100 && !RenderDevice.QaOnCard(f); i++)
		{
			await Delay(50);
		}
		await Delay(2500);
		double usual = RenderDevice.RestSeconds;
		void Touched() => f.RaiseEvent(Wheel(UIElement.PreviewMouseWheelEvent, 0));
		async Task<bool> Rests()
		{
			RenderDevice.RestSeconds = 0.3;
			for (int k = 0; k < 60 && RenderDevice.Held; k++)
			{
				await Delay(50);
				RenderDevice.See();
			}
			RenderDevice.RestSeconds = usual;
			return !RenderDevice.Held;
		}
		if (natural)
		{
			Touched();
			Stopwatch sw = Stopwatch.StartNew();
			while (RenderDevice.Held && sw.Elapsed.TotalSeconds < 150.0)
			{
				await Delay(100);
			}
			say(FormattableString.Invariant($"left alone: {(RenderDevice.Held ? "STILL on the card" : "given back")} after {sw.Elapsed.TotalSeconds:0.0} s, {HoldNow().Line()}"));
			await Delay(20000);
			say($"   and 20 s later: {HoldNow().Line()}");
			Touched();
			await Delay(1500);
		}
		List<double> left = new List<double>();
		for (int i = 1; i <= rounds; i++)
		{
			async Task<string> Turned()
			{
				KeepWatch eye = new KeepWatch(h);
				await Delay(60);
				string told = await KeepWheel(f);
				return told + "; " + eye.Moved();
			}
			string ready = await Turned();
			await Delay(1200);
			double with = HoldNow().Private;
			byte[] card = KeepWatch.Look(h);
			KeepWatch down = new KeepWatch(h);
			bool given = await Rests();
			await Delay(900);
			byte[] soft = KeepWatch.Look(h);
			string went = down.Told(card, soft);
			await Delay((int)(wait * 1000.0));
			Hold raw = HoldNow();
			await KeepRest();
			Hold clean = HoldNow();
			left.Add(clean.Private);
			KeepWatch up = new KeepWatch(h);
			await Delay(150);
			Touched();
			await Delay(1200);
			byte[] again = KeepWatch.Look(h);
			string came = up.Told(soft, again);
			await Rests();
			await Delay(1500);
			long t = Stopwatch.GetTimestamp();
			Touched();
			f.InvalidateVisual();
			Drawn(f);
			double one = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
			bool soft1 = !RenderDevice.Held;
			t = Stopwatch.GetTimestamp();
			RenderDevice.See();
			f.InvalidateVisual();
			Drawn(f);
			double two = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
			await Delay(800);
			await Rests();
			await Delay(1500);
			string first = await Turned();
			await Delay(1000);
			first += RenderDevice.QaOnCard(f) ? "; then on the card in the pause" : "; NOT on the card in the pause after it";
			await Rests();
			RenderDevice.RestSeconds = -1.0;   // (and by the processor alone)
			await Delay(1000);
			string soft2 = await Turned();
			RenderDevice.RestSeconds = usual;
			await Delay(300);
			Touched();
			await Delay(1200);
			say(FormattableString.Invariant($"{i}: on the card {with:0.0} MB, {(given ? "given back" : "NOT given back")}, {wait:0} s later {raw.Private:0.0} MB, collected {clean.Private:0.0} MB, {clean.Handles} handles, heaps {clean.HeapUsed:0.0}+{clean.HeapFree:0.0}, .NET {clean.Gc:0.0}, rest {clean.Rest:0.0}"));
			say($"   to the processor: {went}");
			say($"   to the card:      {came}");
			say(FormattableString.Invariant($"   the first picture after the touch: {one:0} ms{(soft1 ? " (by the processor)" : "")}, the first one on the card: {two:0} ms"));
			say($"   the wheel, always on the card: {ready}");
			say($"   the wheel, as the first touch: {first}");
			say($"   the wheel, by the processor:   {soft2}");
		}
		f.Close();
		if (left.Count > 3)
		{
			say(FormattableString.Invariant($"each round (three times to the processor and back) leaves {Slope(left.Skip(1).ToArray()):+0.00;-0.00} MB"));
		}
	}

	// Only the change itself: nothing else happens in the window. again: a new window each time, as if the last one was closed and
	// another one opened, which takes and gives back the card as well. wheel: the list is moved each time; hold: and the card is given back
	// only before the counting. Counted after every fourth time.
	private static async Task KeepCycles(KeepWorld w, int rounds, double wait, bool again, bool wheel, bool hold, bool kinds, Action<string> say)
	{
		_keepSeen = true;
		FilesWindow f = Off(w, new FilesWindow(wheel ? w.System32 : w.Programs), 1598.0, 917.0);
		await Delay(3000);
		double usual = RenderDevice.RestSeconds;
		List<Hold> all = new List<Hold>();
		Dictionary<string, int> handles = new Dictionary<string, int>();
		Dictionary<string, (int, long)>? early = null;
		for (int i = 0; i <= rounds * 4; i++)
		{
			if (i % 4 == 0)
			{
				if (again)
				{
					f.Close();
				}
				await Delay((int)(wait * 1000.0));
				await KeepRest();
				Hold h = HoldNow();
				all.Add(h);
				handles = i == 4 ? OwnHandles.ByKind() : handles;
				say($"{i,3} times {h.Line()}{(RenderDevice.Held ? ", on the card" : "")}");
				if (kinds && (i == 4 || i == rounds * 4))
				{
					using Blocks now = TakeBlocks();
					Dictionary<string, (int, long)> k = Kinds(now);
					foreach (string line in early == null ? Array.Empty<string>() : MoreOf(early, k, 24))
					{
						say("   " + line);
					}
					early ??= k;
				}
			}
			if (again)
			{
				if (i % 4 != 0)
				{
					f.Close();
					await Delay(900);
				}
				f = Off(w, new FilesWindow(w.Programs), 1598.0, 917.0);
				await Delay(1300);
			}
			else
			{
				f.RaiseEvent(Wheel(UIElement.PreviewMouseWheelEvent, 0));
				await Delay(700);
				if (wheel)
				{
					await KeepWheel(f);
				}
			}
			f.InvalidateVisual();
			Drawn(f);
			RenderDevice.RestSeconds = 0.2;
			for (int k = 0; k < 60 && !again && !(hold && i % 4 != 3) && RenderDevice.Held; k++)
			{
				await Delay(50);
				RenderDevice.See();
			}
			RenderDevice.RestSeconds = usual;
			await Delay(900);
		}
		string More() => string.Join(", ", OwnHandles.ByKind().Select(k => (k.Key, More: k.Value - handles.GetValueOrDefault(k.Key))).Where(k => Math.Abs(k.More) > 2).OrderByDescending(k => k.More).Select(k => $"{k.Key} {k.More:+0;-0}"));
		say("handles more than after the fourth time: " + More());
		f.Close();
		await Delay(3000);
		await KeepRest();
		say("closed     " + HoldNow().Line());
		say("handles more then: " + More());
		await Delay((int)(wait * 1000.0));
		await KeepRest();
		say("and later  " + HoldNow().Line());
		FilePictures.Forget();   // (the pictures of the last folders are kept on purpose, and with them the threads that made them)
		await KeepRest();
		say("no pictures " + HoldNow().Line());
		say("handles more then: " + More());
		Hold[] later = all.Skip(1).ToArray();
		say(FormattableString.Invariant($"each time leaves: private {Slope(later.Select(h => h.Private).ToArray()) / 4.0:+0.00;-0.00} MB, heaps in use {Slope(later.Select(h => h.HeapUsed).ToArray()) / 4.0:+0.00;-0.00}, .NET {Slope(later.Select(h => h.Gc).ToArray()) / 4.0:+0.00;-0.00}, rest {Slope(later.Select(h => h.Rest).ToArray()) / 4.0:+0.00;-0.00}, handles {Slope(later.Select(h => (double)h.Handles).ToArray()) / 4.0:+0.0;-0.0}"));
	}

	// ----- the counters of Windows, taken and let go by many at once, and read while they are closed

	private static async Task KeepStress(int rounds, Action<string> say)
	{
		Pdh.KeepSeconds = 0.0;
		int read = 0, nothing = 0, unloaded = 0;
		await Task.WhenAll(Enumerable.Range(0, 4).Select(n => Task.Run(delegate
		{
			for (int i = 0; i < rounds; i++)
			{
				Pdh p = new Pdh();
				nint c = p.Add(@"\Memory\Free & Zero Page List Bytes");
				Task other = Task.Run(delegate { for (int k = 0; k < 6; k++) { p.Collect(); _ = p.Value(c); } });
				p.Collect();
				Interlocked.Add(ref read, p.Value(c) > 0.0 ? 1 : 0);
				p.Dispose();
				p.Dispose();
				other.Wait();
				Interlocked.Add(ref nothing, p.Value(c) == 0.0 && !p.Collect() ? 1 : 0);
				Thread.Sleep((i * 7 + n * 3) % 25);
				Interlocked.Add(ref unloaded, Pdh.QaLoaded ? 0 : 1);
			}
		})));
		await Delay(500);
		say($"{rounds * 4} times: read {read}, nothing after the end {nothing}, found unloaded {unloaded}, loaded at the end {Pdh.QaLoaded}");
	}

	[DllImport("user32.dll")] private static extern bool PrintWindow(nint window, nint dc, uint how);
}
