#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Win81Layer;

// The checks of the engine: on a made-up Windows (Pretend) and a registry key of its own, with NoticesSample.Paper as the screen.
internal static partial class NoticesDiagnostics
{
	private static readonly (string Name, Action Check)[] EngineParts =
	{
		("engine notes", NotesOfSwitch),
		("engine order", OrderOfCalls),
		("engine whose", WhoseIsIt),
		("engine first", FirstOfAProgram),
		("engine storm", StormOnce),
		("engine gaps", Gaps),
		("engine changed", ChangedInWindows),
		("engine hold", HeldBack),
		("engine away", WhileAway),
		("engine cards", OneCard),
		("engine list", TheList),
		("engine click", TheClick),
		("engine rules", TheRules),
		("engine codes", TheCodes),
		("engine book", TheBook),
		("engine one name", OneNameForAll),
		("engine stuck", StuckRow),
		("engine end", EndWins),
		("engine deaf", NobodyTells),
		("engine old ones", OldOnes),
		("engine busy", BusyBook),
		("engine harm", MadeToHarm),
		("engine kept", NothingKept),
		("engine after a kill", AfterAKill),
		("engine mode", QuietGoesWithThem),
		("engine guards", GuardsAreLeftAlone),
		("engine real", AskedOfWindows),
		("engine rest", EngineAtRest),
		("engine words", NoWordsInTheLog)
	};

	private const string W = Pretend.Words;

	// --- 1. the switch and its notes ---

	private static void NotesOfSwitch()
	{
		using Pretend w = new Pretend();
		NoticesSwitch.Allow();
		void Programs()
		{
			w.Has("Zqx.Nothing", enabled: 1);
			w.Has("Zqx.One", banner: 1);
			w.Has("Zqx.Own", banner: 1, sound: "ms-winsoundevent:Notification.IM");
			w.Has("Zqx.Silent", sound: "");
			w.Has("Zqx.SilentOne", banner: 1, sound: "", added: 5L);
			w.Has("Zqx.Quiet", banner: 0, sound: "C:\\zqx\\a.wav");
			w.Has("Zqx.QuietAll", banner: 0, sound: "");
			w.Has(@"Zqx\Deep\Name.exe", banner: 1, inList: 1);
			w.Has(@"Zqx\Deep", added: 7L);
			w.Has("Zqx=1|-|=x", sound: "=|-");
			w.Has("Zqx.Two", banner: 2, sound: "-");
			w.Has("Zqx.Long" + new string('x', 200), banner: 1);
			w.Has("Ζκξ ελληνικά", sound: "ήχος");
		}
		Programs();
		string[] all = NoticesSwitch.Programs().ToArray();
		T.Check("every program is found, also those whose name is a path", all.Length == 13 && all.Contains(@"Zqx\Deep\Name.exe") && all.Contains(@"Zqx\Deep") && !all.Contains("Zqx"), all.Length + "");
		string before = w.Look();
		Stopwatch sw = Stopwatch.StartNew();
		bool taken = all.All(p => NoticesSwitch.Take(p));
		double each = sw.Elapsed.TotalMilliseconds / all.Length;
		T.Check("taken: no banner, no sound, and a note for each", taken && w.Notes == all.Length && all.All(p => w.Value(p, "ShowBanner") is 0 && w.Value(p, "SoundFile") is ""), $"{each:0.00} ms each");
		T.Check("... and nothing else is written", Without(w.Look()) == Without(before));
		int n = NoticesSwitch.Back();
		string after = w.Look();
		// where there was no value Windows gets the 1 its own page writes; everything else stands there letter for letter as it was
		string expected = string.Join("\n", before.Split('\n').Select(static l => l));
		T.Check("back: value for value as it was", n == all.Length && w.Notes == 0 && Same(before, after), Difference(before, after));
		T.Check("a second time does nothing", NoticesSwitch.Back() == 0 && w.Look() == after);
		T.Check("nothing is taken after that", !NoticesSwitch.Take("Zqx.One") && w.Look() == after && w.Notes == 0);

		// a key that was not there, or had nothing in it
		NoticesSwitch.Allow();
		w.Key("Zqx.Empty", write: true)!.Dispose();
		bool two = NoticesSwitch.Take("Zqx.New") && NoticesSwitch.Take("Zqx.Empty") && w.Value("Zqx.New", "ShowBanner") is 0;
		NoticesSwitch.Back();
		T.Check("a key made by us goes again, one of Windows stays", two && w.Key("Zqx.New") == null && w.Value("Zqx.Empty", "ShowBanner") is 1 && w.Value("Zqx.Empty", "SoundFile") == null && w.Notes == 0);

		// what the user changes meanwhile stays
		NoticesSwitch.Allow();
		foreach (string p in all)
		{
			NoticesSwitch.Take(p);
		}
		w.Has("Zqx.One", banner: 1);
		w.Has("Zqx.Own", sound: "ms-winsoundevent:Notification.Mail");
		w.Has("Zqx.Nothing", enabled: 0);
		Registry.CurrentUser.DeleteSubKey(w.Root + @"\Settings\Zqx.Two");
		NoticesSwitch.Back();
		T.Check("what the user changed meanwhile stays as he made it", w.Value("Zqx.One", "ShowBanner") is 1 && w.Value("Zqx.One", "SoundFile") == null && w.Value("Zqx.Own", "SoundFile") is "ms-winsoundevent:Notification.Mail" && w.Value("Zqx.Own", "ShowBanner") is 1 && w.Value("Zqx.Nothing", "Enabled") is 0);
		T.Check("a program that is gone is not made again", w.Key("Zqx.Two") == null && w.Notes == 0);

		// somebody gives everything back in the middle of it
		foreach (string at in new[] { "noted", "banner", "sound" })
		{
			foreach (string p in new[] { "Zqx.Own", "Zqx.Silent", "Zqx.Late" + at })
			{
				string was = w.Look();
				NoticesSwitch.Allow();
				NoticesSwitch.Step = s =>
				{
					if (s == at)
					{
						NoticesSwitch.Step = null;
						NoticesSwitch.Back();
					}
				};
				bool got = NoticesSwitch.Take(p);
				NoticesSwitch.Step = null;
				T.Check($"given back in the middle of taking ({at}, {p[4..]}): nothing stays written", !got && w.Notes == 0 && Same(was, w.Look()), Difference(was, w.Look()));
			}
		}

		// giving back that is cut short is finished by the next one
		NoticesSwitch.Allow();
		string whole = w.Look();
		string[] some = { "Zqx.One", "Zqx.Own", "Zqx.Silent", "Zqx.Quiet" };
		foreach (string p in some)
		{
			NoticesSwitch.Take(p);
		}
		int done = 0;
		NoticesSwitch.Step = _ =>
		{
			if (++done == 2)
			{
				throw new InvalidOperationException();
			}
		};
		NoticesSwitch.Back();
		NoticesSwitch.Step = null;
		int left = w.Notes;
		NoticesSwitch.Back();
		T.Check("given back half way, the next one does the rest", left == 2 && w.Notes == 0 && Same(whole, w.Look()), left + " left; " + Difference(whole, w.Look()));

		// notes that cannot be read, and values of another kind
		using (RegistryKey was = Registry.CurrentUser.CreateSubKey(w.Root + @"\Notices\Was"))
		{
			int i = 0;
			foreach (object bad in new object[] { "", "|", "1", "x|-", "1|abc", "|=a", 7, "99999999999|-", "-|" })
			{
				w.Has("Zqx.Broken" + i, banner: 0, sound: "", enabled: 1);
				was.SetValue("Zqx.Broken" + i++, bad);
			}
			NoticesSwitch.Back();
			T.Check("a note that cannot be read: the banner is there again in any case", Enumerable.Range(0, i).All(k => w.Value("Zqx.Broken" + k, "ShowBanner") is 1 && w.Value("Zqx.Broken" + k, "SoundFile") == null) && w.Notes == 0);
		}
		using (RegistryKey k = w.Key("Zqx.Odd", write: true)!)
		{
			k.SetValue("ShowBanner", "1");
		}
		NoticesSwitch.Allow();
		w.Has("Zqx.Disabled", enabled: 0);
		T.Check("a value of another kind, or switched off in Windows: not touched", !NoticesSwitch.Take("Zqx.Odd") && !NoticesSwitch.Take("Zqx.Disabled") && !NoticesSwitch.Take("") && w.Notes == 0 && w.Value("Zqx.Odd", "ShowBanner") is "1" && w.Value("Zqx.Disabled", "ShowBanner") == null);
		T.Check("notes say what they were told", new (uint?, string?)[] { (null, null), (0u, null), (1u, ""), (4294967295u, "a|b"), (null, "=|-"), (null, "-"), (3u, "|") }.All(static x => NoticesSwitch.Parse(NoticesSwitch.Note(x.Item1, x.Item2)) == x));

		// the switch for the setup: the real way in, on the made-up key
		NoticesSwitch.Allow();
		NoticesSwitch.Take("Zqx.Own");
		Program.Main(new[] { NoticesSwitch.Switch });
		T.Check("--notices-back gives back and ends", w.Notes == 0 && w.Value("Zqx.Own", "ShowBanner") is 1 && NoticesSwitch.Stopped);

		// many at once: two that give back, two that take
		string calm = w.Look();
		Task[] many = Enumerable.Range(0, 4).Select(i => Task.Run(delegate
		{
			for (int k = 0; k < 60; k++)
			{
				if (i < 2)
				{
					NoticesSwitch.Allow();
					NoticesSwitch.Take(some[k % some.Length]);
				}
				else
				{
					NoticesSwitch.Back();
				}
			}
		})).ToArray();
		Task.WaitAll(many);
		NoticesSwitch.Back();
		T.Check("taken and given back by four at once: as before in the end", w.Notes == 0 && Same(calm, w.Look()), Difference(calm, w.Look()));
		NoticesSwitch.Forget();
		using RegistryKey? home = Registry.CurrentUser.OpenSubKey(w.Root + @"\Notices");
		T.Check("when the shell leaves nothing of ours stays", home == null);

		static string Without(string look) => string.Join("\n", look.Split('\n').Where(static l => !l.Contains(":ShowBanner=") && !l.Contains(":SoundFile=")));
	}

	// The same, except that a 1 stands where there was nothing, and that an empty key is as good as none.
	private static bool Same(string before, string after) => Difference(before, after).Length == 0;

	private static string Difference(string before, string after)
	{
		HashSet<string> a = before.Split('\n').ToHashSet(), b = after.Split('\n').ToHashSet();
		IEnumerable<string> gone = a.Where(l => !b.Contains(l) && l != @"\Zqx.Empty"), came = b.Where(l => !a.Contains(l) && !(l.EndsWith(":ShowBanner=DWord 1", StringComparison.Ordinal) && !a.Any(x => x.StartsWith(l[..^1], StringComparison.Ordinal))));
		return string.Join("; ", gone.Select(static l => "-" + l).Concat(came.Select(static l => "+" + l)));
	}

	// --- 2. the order of the calls, as it stands in the program that was built ---

	private static readonly Dictionary<short, OpCode> Codes_ = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(static f => (OpCode)f.GetValue(null)!).ToDictionary(static o => o.Value);

	private static List<string> Calls(Type t, string method)
	{
		const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
		List<string> calls = new List<string>();
		MethodInfo? m = t.GetMethods(all).FirstOrDefault(m => m.Name == method) ?? t.GetNestedTypes(all).SelectMany(n => n.GetMethods(all)).FirstOrDefault(m => m.Name.Contains("<" + method + ">", StringComparison.Ordinal));
		byte[] il = m?.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>();
		for (int i = 0; i < il.Length;)
		{
			OpCode op = Codes_[il[i] == 0xFE ? unchecked((short)(0xFE00 | il[i + 1])) : il[i]];
			i += op.Size;
			if (op.OperandType == OperandType.InlineMethod)
			{
				MethodBase? c = m!.Module.ResolveMethod(BitConverter.ToInt32(il, i), m.DeclaringType!.IsGenericType ? m.DeclaringType.GetGenericArguments() : null, m.IsGenericMethod ? m.GetGenericArguments() : null);
				calls.Add(c?.DeclaringType?.Name + "." + c?.Name);
			}
			i += op.OperandType switch
			{
				OperandType.InlineNone => 0,
				OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
				OperandType.InlineVar => 2,
				OperandType.InlineI8 or OperandType.InlineR => 8,
				OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
				_ => 4
			};
		}
		return calls;
	}

	// (the wrong order, to see that it is found)
	private static void Wrong()
	{
		Notices.TakeAllAway();
		NoticesSwitch.Back();
	}

	private static void OrderOfCalls()
	{
		const string back = "NoticesSwitch.Back";
		static bool Before(List<string> calls, string first, string then, int nth = 1)
		{
			int a = calls.IndexOf(first), b = -1;
			for (int i = 0; i < nth; i++)
			{
				b = calls.IndexOf(then, b + 1);
				if (b < 0)
				{
					return false;
				}
			}
			return a >= 0 && a < b;
		}
		static string First(List<string> calls, params string[] but) => calls.FirstOrDefault(c => !but.Contains(c) && !c.StartsWith("String.", StringComparison.Ordinal)) ?? "";
		T.Check("the order of calls is read from the program, and a wrong one is seen", !Before(Calls(typeof(NoticesDiagnostics), nameof(Wrong)), back, "Notices.TakeAllAway") && First(Calls(typeof(NoticesDiagnostics), nameof(Wrong))) != back && Calls(typeof(NoticesDiagnostics), "nobody").Count == 0);
		List<string> main = Calls(typeof(Program), "Main");
		T.Check("the switch by hand: nothing else before it", First(main) == back);
		main = main.Skip(main.IndexOf(back) + 1).ToList();
		T.Check("supervisor: first of all it gives back", First(main) == back && Before(main, back, "EarlyShell.Start") && Before(main, back, "BootTimeline.Mark") && Before(main, back, "Program.Run"), First(main));
		List<string> kills = Calls(typeof(App), "SupervisorKillShells");
		T.Check("... before it ends a launcher that stands still, and after", string.Join(",", kills) == back + ",App.SupervisorKillAll,NoticesSwitch.BackAfter", string.Join(",", kills));
		List<string> all = Calls(typeof(App), "SupervisorKillAll");
		T.Check("... and there is no other way to them", all.Contains("App.SupervisorKillPid") && Callers("App.SupervisorKillAll").SequenceEqual(new[] { "App.SupervisorKillShells" }) && Callers("App.SupervisorKillPid").Order().SequenceEqual(new[] { "App.SupervisorKillAll", "App.SupervisorSettle" }), string.Join(",", Callers("App.SupervisorKillPid")));
		T.Check("... one that does not get well", Before(Calls(typeof(App), "SupervisorSettle"), back, "App.SupervisorKillPid"));
		T.Check("... one that ended", First(Calls(typeof(App), "OnSupervisedShellExited")) == back);
		List<string> loop = Calls(typeof(App), "RunSupervisor");
		loop = loop.Count > 0 && loop.Contains(back) ? loop : Callers("App.SupervisorKillShells").Select(static c => Calls(typeof(App), c[4..])).FirstOrDefault(static c => c.Contains(back) && c.Contains("InteractiveProcessLauncher.TryStartManagedShell")) ?? new List<string>();
		T.Check("... before it starts a new one, waits or gives up", Before(loop, back, "App.SupervisorSessionHold") && Before(loop, back, "InteractiveProcessLauncher.TryStartManagedShell") && Before(loop, back, "ShellSupervisor.RecoverAfterOurExit"));
		T.Check("... and when nobody starts one again", First(Calls(typeof(ShellSupervisor), "RecoverAfterOurExit")) == back);
		T.Check("the older watchdog", Before(Calls(typeof(App), "RunWatchdog"), back, "Process.Kill") && Before(Calls(typeof(App), "RunWatchdog"), "Process.Kill", "NoticesSwitch.BackAfter"));
		List<string> end = Calls(typeof(App), "Cleanup");
		T.Check("every end of the launcher: before anything that can take time", Before(end, "NoticesWatch.End", "File.WriteAllText") && First(end, "Interlocked.Exchange", "ManualResetEventSlim.Set", "EventWaitHandle.Set") == "NoticesWatch.End", First(end, "Interlocked.Exchange"));
		T.Check("... and the next start", Before(Calls(typeof(App), "OnShellStartup"), back, "App.ApplyProcessRenderMode") || Callers("App.ApplyProcessRenderMode").Any(static c => Before(Calls(typeof(App), c[4..]), back, "App.ApplyProcessRenderMode")));
		List<string> rescue = Calls(typeof(Rescue), "NativeDesktop");
		T.Check("the rescue page", Before(rescue, back, "Rescue.End") && Before(rescue, "Rescue.End", "NoticesSwitch.BackAfter"));
		T.Check("when the shell is taken from the PC", Before(Calls(typeof(NoticesSwitch), "Forget"), "Key.Texts", "Key.Drop") && Callers("NoticesSwitch.Forget").Any(static c => c.StartsWith("PutAllBack", StringComparison.Ordinal)));

		static List<string> Callers(string of)
		{
			const BindingFlags every = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
			List<string> found = new List<string>();
			foreach (Type t in of.StartsWith("App.", StringComparison.Ordinal) ? new[] { typeof(App) } : new[] { typeof(PutAllBack) })
			{
				foreach (MethodInfo m in t.GetMethods(every).Concat(t.GetNestedTypes(every).SelectMany(static n => n.GetMethods(every))))
				{
					if (Calls(m.DeclaringType!, m.Name).Contains(of))
					{
						found.Add(m.Name.StartsWith('<') ? t.Name + "." + m.Name[1..m.Name.IndexOf('>')] : t.Name + "." + m.Name);
					}
				}
			}
			return found.Distinct().ToList();
		}
	}

	// --- 3. whose is it ---

	private static void WhoseIsIt()
	{
		const long ms = TimeSpan.TicksPerMillisecond, never = long.MaxValue;
		long a = 1000000L * ms;
		(string, long From, long To, long Told, NoticeWhose Is)[] table =
		{
			("held since long ago", a - 5000 * ms, never, a + 90 * ms, NoticeWhose.Ours),
			("held since the moment it came", a, never, a + 90 * ms, NoticeWhose.Ours),
			("the switch 30 ms after it", a + 30 * ms, never, a + 90 * ms, NoticeWhose.Ours),
			("the switch 60 ms after it", a + 60 * ms, never, a + 90 * ms, NoticeWhose.Look),
			("the switch 200 ms after it", a + 200 * ms, never, a + 90 * ms, NoticeWhose.Windows),
			("never held", never, never, a + 90 * ms, NoticeWhose.Windows),
			("given back before it", a - 5000 * ms, a - ms, a + 90 * ms, NoticeWhose.Windows),
			("given back 20 ms after it", a - 5000 * ms, a + 20 * ms, a + 90 * ms, NoticeWhose.Windows),
			("given back 60 ms after it", a - 5000 * ms, a + 60 * ms, a + 90 * ms, NoticeWhose.Look),
			("given back 200 ms after it", a - 5000 * ms, a + 200 * ms, a + 90 * ms, NoticeWhose.Ours),
			("not told yet, the switch 30 ms after it", a + 30 * ms, never, 0L, NoticeWhose.Ours),
			("not told yet, the switch 50 ms after it", a + 50 * ms, never, 0L, NoticeWhose.Windows)
		};
		foreach ((string what, long from, long to, long told, NoticeWhose want) in table)
		{
			NoticeWhose got = NoticesRules.Whose(from, to, a, told);
			T.Check("whose: " + what, got == want, got + "");
		}
		// the switch in the middle of it, and Windows looking early and late: always once
		foreach (double at in new[] { 1.0, 30.0, 60.0, 89.0, 200.0 })
		{
			foreach (double reads in new[] { 46.0, 88.0 })
			{
				using Pretend w = new Pretend();
				w.Has("Zqx.Mail", banner: 1);
				w.Kept.NoticesPrograms = "Zqx.Mail=banner;windows;sound";
				(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
				Sent s = w.Send("Zqx.Mail", W, reads: reads);
				w.Go(at);
				e.SetRule("Zqx.Mail", new NoticeRule());
				w.Go(20000.0);
				T.Check($"the switch {at:0} ms after it came, Windows reads it after {reads:0}: once", w.Seen(p, s) == 1, $"Windows {s.Windows}, seen {w.Seen(p, s)}: {Last(w)}");
			}
		}
	}

	private static string Last(Pretend w) => string.Join(" | ", w.Said.TakeLast(5));

	// --- many at once, in any order ---

	private static void StormOnce()
	{
		using Pretend w = new Pretend();
		Random r = new Random(81);
		for (int i = 0; i < 8; i++)
		{
			w.Has("Zqx.P" + i, banner: 1);
		}
		(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
		List<Sent> sent = new List<Sent>();
		for (int i = 0; i < 200; i++)
		{
			sent.Add(w.Send("Zqx.P" + r.Next(8), W + " " + i, readable: r.Next(4) == 0 ? r.Next(1, 1600) : 0.0, reads: 46.0 + r.Next(40), tells: 90.0 + r.Next(60)));
			w.Go(15.0);
		}
		w.Go(10000.0);
		int[] seen = sent.Select(s => w.Seen(p, s)).ToArray();
		T.Check("200 in 3 s, readable in any order: each exactly once", seen.All(static n => n == 1), $"missing {seen.Count(static n => n == 0)}, twice {seen.Count(static n => n > 1)}, by Windows {sent.Count(static s => s.Windows)}");
		T.Check("... each with its own words", sent.All(s => p.Told.Find(t => t.What == "show " + s.Id).Notice?.Title == s.Title));
		T.Check("... counted", e.Count.All == 200 && e.Count.By.Sum(static b => b.Count) == 200, e.Count.All + "");
		T.Check("... and nothing is left that waits", w.Waiting == 0, w.Waiting + "");
		// one number lower than the last, readable only after it
		Sent low = w.Send("Zqx.P0", W + " low", readable: 700.0), high = w.Send("Zqx.P1", W + " high");
		w.Go(400.0);
		bool only = w.Seen(p, high) == 1 && w.Seen(p, low) == 0;
		w.Go(3000.0);
		T.Check("a lower number that can be read after a higher one", only && w.Seen(p, low) == 1 && w.Seen(p, high) == 1);
		// Windows gives a number out a second time
		w.Delete(high);
		Sent twice = w.Send("Zqx.P1", W + " again", number: high.Number);
		w.Go(3000.0);
		T.Check("the same number with another time is another one", twice.Number == high.Number && w.Seen(p, twice) == 1);
		// told three times of the same
		w.Told!();
		w.Told!();
		w.Go(3000.0);
		T.Check("told again without anything new: nothing", w.Seen(p, twice) == 1 && w.Seen(p, low) == 1 && w.Waiting == 0);
		// the book is being written to for a while
		w.Instead = NoticesBook.Found.Busy;
		Sent busy = w.Send("Zqx.P2", W + " busy");
		w.Go(300.0);
		w.Instead = null;
		w.Go(3000.0);
		T.Check("the book was busy: it comes a moment later", w.Seen(p, busy) == 1 && e.State == NoticesState.Ours);
	}

	// --- while we were not there ---

	private static void Gaps()
	{
		// the launcher dies; 2 come while nobody shows anything, then the supervisor gives back, then 1 more that Windows shows
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.Mail", banner: 1);
			w.Has("Zqx.Chat");
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			Sent old = w.Send("Zqx.Mail", W + "0");
			w.Go(3000.0);
			e.Close();
			T.Check("a launcher that dies leaves the notes", w.Notes == 2 && !w.On("Zqx.Mail"));
			Sent a = w.Send("Zqx.Mail", W + "1");
			w.Go(20.0);
			Sent b = w.Send("Zqx.Chat", W + "2");
			w.Go(3000.0);
			NoticesSwitch.Back();
			Sent c = w.Send("Zqx.Mail", W + "3");
			w.Go(3000.0);
			T.Check("... they are lost to the screen, until the supervisor has given back", !a.Windows && !b.Windows && c.Windows);
			(e, p) = w.Begin();
			w.Go(3000.0);
			T.Check("the next launcher says what nobody saw, as one card, and only that", p.Up is [{ Kind: NoticeKind.Summary, Summary: { Why: NoticeHold.NotRunning, Count: 2 } s }] && s.Text == "Chat 1, Mail 1" && e.Count.All == 2, $"{p.Up.Count}, {p.Up.FirstOrDefault()?.Summary?.Text}, count {e.Count.All}");
			Sent d = w.Send("Zqx.Mail", W + "4");
			w.Go(3000.0);
			e.Close();
			NoticesSwitch.Back();
			(e, p) = w.Begin();
			w.Go(3000.0);
			T.Check("... and nothing when nothing was missed", p.Up.Count == 0 && e.Count.All == 0 && !d.Windows, p.Up.Count + "");
			// it dies between handing one over and the picture of it
			Notices.Screen = new NoticesScreen();
			Sent f = w.Send("Zqx.Mail", W + "5");
			w.Go(92.0, pump: false);
			e.Close();
			Notices.Engine = new NoticesEngine();
			Pump();
			NoticesSwitch.Back();
			(e, p) = w.Begin();
			w.Go(3000.0);
			T.Check("one that was never drawn counts as missed, and one alone comes itself", p.Up is [{ Kind: NoticeKind.Program, Silent: true }] && p.Up[0].Id == f.Id, $"{p.Up.Count} {p.Up.FirstOrDefault()?.Kind}");
		}
		// held back in a game, and then it dies
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.Mail", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			w.Scene = w.Scene with { Game = true };
			w.Send("Zqx.Mail", W + "1");
			w.Go(3000.0);
			w.Scene = w.Scene with { Game = false, Quiet = false };
			e.SetRule("Zqx.List", new NoticeRule(NoticePlace.ListOnly));
			w.Send("Zqx.List", W + "2");
			w.Go(1000.0);
			w.Send("Zqx.List", W + "3");
			w.Go(900.0);
			e.Close();
			NoticesSwitch.Back();
			(e, p) = w.Begin();
			w.Go(3000.0);
			T.Check("what was held when it died is told by the next one", p.Up.Count == 1 && p.Told.Exists(static t => t.Notice is { Kind: NoticeKind.Program or NoticeKind.Summary }), $"{p.Up.Count}");
		}
		// locked: Windows has them on its lock screen
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.Mail", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			w.Lock(true);
			T.Check("locked: given back at once", w.Notes == 0 && w.On("Zqx.Mail"));
			w.Go(100.0);
			Sent a = w.Send("Zqx.Mail", W + "1"), b = w.Send("Zqx.Mail", W + "2");
			w.Go(5000.0);
			T.Check("... Windows shows them, we do not", a.Windows && b.Windows && p.Up.Count == 0 && e.State == NoticesState.Waiting && e.Who("Zqx.Mail") is { By: NoticeOwner.Windows, Why: NoticeWhy.NotNow });
			w.Lock(false);
			w.Go(3000.0);
			T.Check("unlocked: ours again, and one card for what came", e.State == NoticesState.Ours && !w.On("Zqx.Mail") && p.Up is [{ Kind: NoticeKind.Summary, Summary: { Why: NoticeHold.Locked, Count: 2 } }], $"{e.State} {p.Up.Count} {p.Up.FirstOrDefault()?.Summary?.Why}");
			// a card is up and unseen when it is locked; the notice comes in the same moment as the lock
			p.Up.Clear();
			w.Go(60000.0);
			Sent c = w.Send("Zqx.Mail", W + "3");
			w.Go(20.0);
			w.Lock(true);
			w.Go(20000.0);
			w.Lock(false);
			w.Go(5000.0);
			T.Check("one that came with the lock is not lost", w.Seen(p, c) >= 1, w.Seen(p, c) + "");
		}
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.Mail", banner: 1);
			w.IsUnlocked = false;
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			w.Go(10000.0);
			T.Check("started while locked: nothing is taken", e.State == NoticesState.Waiting && w.Notes == 0);
			w.IsUnlocked = true;
			w.ToldSession!(false);
			w.Go(2000.0);
			T.Check("... and then it is", e.State == NoticesState.Ours && w.Notes == 1);
		}
		// Windows has made a new book: the numbers begin again
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.Mail", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			w.Send("Zqx.Mail", W + "1");
			w.Send("Zqx.Mail", W + "2");
			w.Go(5000.0);
			w.Sql("delete from Notification");
			w.Next = 1L;
			Sent a = w.Send("Zqx.Mail", W + "3"), b = w.Send("Zqx.Mail", W + "4");
			w.Go(5000.0);
			T.Check("a new book with numbers from the beginning", w.Seen(p, a) == 1 && w.Seen(p, b) == 1 && e.Count.All == 2, $"{w.Seen(p, a)} {w.Seen(p, b)} count {e.Count.All}");
			w.Instead = NoticesBook.Found.Strange;
			Sent c = w.Send("Zqx.Mail", W + "5");
			w.Go(5000.0);
			T.Check("a book we cannot read: Windows has them, and the page knows", e.State == NoticesState.Unknown && w.Notes == 0 && w.On("Zqx.Mail"), e.State + "");
			w.Instead = null;
			e.Ticked();
			w.Go(5000.0);
			T.Check("... until it can be read again, and nothing is lost", e.State == NoticesState.Ours && w.Notes == 1 && w.Seen(p, c) >= 1, $"{e.State} {w.Seen(p, c)}");
		}
		// the shell stands still
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.Mail", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			Sent a = w.Send("Zqx.Mail", W + "1");
			w.Go(1400.0, pump: false);
			bool still = w.Notes == 1;
			w.Go(400.0, pump: false);
			T.Check("the shell stands still: after 1.5 s Windows has them", still && w.Notes == 0 && e.State == NoticesState.Waiting, e.State + "");
			w.Go(60000.0, pump: false);
			T.Check("... and they are not taken before it answers", w.Notes == 0 && w.On("Zqx.Mail"));
			Sent b = w.Send("Zqx.Mail", W + "2");
			w.Go(5000.0, pump: false);
			w.Go(5000.0);
			T.Check("... then ours again, and the one it had is still shown", e.State == NoticesState.Ours && w.Notes == 1 && w.Seen(p, a) == 1 && b.Windows && w.Seen(p, b) == 1, $"{e.State} {w.Seen(p, a)} {w.Seen(p, b)}");
			// it cannot draw: three times, and then it is Windows'
			p.Takes = static _ => NoticeTaken.Failed;
			w.Send("Zqx.Mail", W + "3");
			w.Go(1000.0);
			w.Send("Zqx.Mail", W + "4");
			w.Go(1000.0);
			bool twice = e.State == NoticesState.Ours;
			w.Send("Zqx.Mail", W + "5");
			w.Go(1000.0);
			T.Check("three that could not be drawn: Windows has them", twice && e.State == NoticesState.Failed && w.Notes == 0, e.State + "");
			p.Takes = null;
			e.Ticked();
			w.Go(1000.0);
			bool stays = e.State == NoticesState.Failed;
			_ = e.UseOurs(true);
			w.Go(1000.0);
			T.Check("... until Try again", stays && e.State == NoticesState.Ours && w.Notes == 1, e.State + "");
		}
		// nobody watches over us; Windows' service begins anew; switched off as a whole
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.Mail", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			w.IsWatched = false;
			e.Ticked();
			w.Go(30000.0);
			bool once = e.State == NoticesState.Ours;
			e.Ticked();
			w.Go(10.0);
			T.Check("nobody watches over us, seen twice: Windows has them", once && e.State == NoticesState.Waiting && w.Notes == 0, once + " " + e.State);
			w.IsWatched = true;
			e.Ticked();
			w.Go(1000.0);
			T.Check("... and ours again with the next look", e.State == NoticesState.Ours && w.Notes == 1, e.State + "");
			w.ToldAnew!();
			T.Check("Windows' service begins anew: given back at once", w.Notes == 0);
			w.Go(1000.0);
			T.Check("... then ours, and late", e.State == NoticesState.Late && Notices.Ours && e.Who("Zqx.Mail").By == NoticeOwner.Ours, e.State + "");
			Sent a = w.Send("Zqx.Mail", W + "1", tells: 1e7);
			e.Ticked();
			w.Go(5000.0);
			T.Check("... Windows shows, so the screen is looked at, and it is once", w.Seen(p, a) == 1, $"{a.Windows} {w.Seen(p, a)}: {Last(w)}");
			e.Close();
			(e, p) = w.Begin();
			T.Check("... a launcher started again in the same session knows it", e.State == NoticesState.Late, e.State + "");
			using (RegistryKey k = Registry.CurrentUser.CreateSubKey(w.Root + @"\PushNotifications"))
			{
				k.SetValue("ToastEnabled", 0, RegistryValueKind.DWord);
			}
			e.Ticked();
			w.Go(10.0);
			T.Check("switched off in Windows as a whole", e.State == NoticesState.OffInWindows && w.Notes == 0, e.State + "");
		}
		// the end
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.Mail", banner: 1, sound: "zqx.wav");
			string was = w.Look();
			(NoticesWatch e, _) = w.Begin();
			int n = NoticesWatch.End();
			T.Check("the end gives back before it returns", n == 1 && w.Notes == 0 && Same(was, w.Look()), Difference(was, w.Look()));
			w.Send("Zqx.Mail", W + "1");
			w.Send("Zqx.New", W + "2");
			e.Ticked();
			w.Go(70000.0);
			T.Check("... and nothing is taken after it", w.Notes == 0 && w.On("Zqx.Mail") && w.On("Zqx.New"));
		}
	}

	// --- the user changes something in Windows, or somebody else gives back ---

	private static void ChangedInWindows()
	{
		using Pretend w = new Pretend();
		w.Has("Zqx.Mail", banner: 1);
		w.Has("Zqx.Chat", banner: 0);
		w.Has("Symantec.Zqx", banner: 1);
		w.Has("Zqx.Off", enabled: 0);
		(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
		T.Check("only what is ours is taken", w.Notes == 1 && w.On("Symantec.Zqx") && w.NoteOf("Zqx.Chat") == null && e.Who("Symantec.Zqx") == new NoticeWho(NoticeOwner.Windows, NoticeWhy.Fixed) && e.Who("Zqx.Off") == new NoticeWho(NoticeOwner.Nobody, NoticeWhy.OffInWindows) && e.Who("Zqx.Chat") == new NoticeWho(NoticeOwner.Nobody, NoticeWhy.QuietInWindows));
		Sent quiet = w.Send("Zqx.Chat", W + "q"), safe = w.Send("Symantec.Zqx", W + "s");
		w.Go(3000.0);
		T.Check("without a banner in Windows: the list only. Left to Windows: not even counted", w.Seen(p, quiet) == 0 && w.Seen(p, safe) == 1 && safe.Windows && e.Count.All == 1 && e.Count.By[0].Program == "Zqx.Chat");
		void User(string program, int? banner = null, string? sound = null, int? enabled = null)
		{
			w.Has(program, banner: banner, sound: sound, enabled: enabled);
			w.Told?.Invoke();
			w.Go(3000.0);
			Thread.Sleep(60);   // (the registry's own times move in steps)
		}
		User("Zqx.Mail", sound: "zqx.wav");
		T.Check("another sound chosen in Windows: kept for later, and silent again", w.Value("Zqx.Mail", "SoundFile") is "" && w.NoteOf("Zqx.Mail") == "1|=zqx.wav", w.NoteOf("Zqx.Mail") ?? "");
		User("Zqx.Mail", banner: 1);
		bool again = !w.On("Zqx.Mail");
		User("Zqx.Mail", banner: 1);
		T.Check("its banner switched on in Windows: taken again, twice", again && !w.On("Zqx.Mail") && e.Who("Zqx.Mail").By == NoticeOwner.Ours);
		User("Zqx.Mail", banner: 1);
		T.Check("... the third time it is as he wants it", w.On("Zqx.Mail") && w.Value("Zqx.Mail", "SoundFile") is "zqx.wav" && w.Notes == 0 && e.Who("Zqx.Mail") == new NoticeWho(NoticeOwner.Windows, NoticeWhy.Chosen), e.Who("Zqx.Mail") + "");
		Sent his = w.Send("Zqx.Mail", W + "1");
		w.Go(3000.0);
		T.Check("... and shown by Windows only", his.Windows && w.Seen(p, his) == 1);
		e.SetRule("Zqx.Mail", new NoticeRule(By: NoticeOwner.Ours));
		w.Go(10.0);
		T.Check("... until our page says ours", !w.On("Zqx.Mail") && w.Notes == 1);
		User("Zqx.Mail", enabled: 0);
		T.Check("switched off in Windows: off", w.Notes == 0 && e.Who("Zqx.Mail") == new NoticeWho(NoticeOwner.Nobody, NoticeWhy.OffInWindows) && w.Value("Zqx.Mail", "ShowBanner") is 1);
		User("Zqx.Mail", enabled: 1);
		T.Check("... and on again: ours", w.Notes == 1 && !w.On("Zqx.Mail"), w.Notes + "");
		e.SetRule("Zqx.Mail", new NoticeRule(By: NoticeOwner.Windows));
		w.Go(10.0);
		T.Check("left to Windows on our page: back at once", w.Notes == 0 && w.On("Zqx.Mail"));
		e.SetRule("Zqx.Mail", new NoticeRule());
		w.Go(10.0);
		// another process takes the notes
		using (RegistryKey k = w.Key("Zqx.Mail", write: true)!)
		{
			k.SetValue("ShowBanner", 1, RegistryValueKind.DWord);
			k.DeleteValue("SoundFile");
		}
		Registry.CurrentUser.DeleteSubKeyTree(w.Root + @"\Notices\Was");
		w.Told!();
		w.Go(50000.0);
		T.Check("given back from outside: not again for a minute", e.State == NoticesState.Waiting && w.Notes == 0 && w.On("Zqx.Mail"), e.State + "");
		w.Go(20000.0);
		T.Check("... and then it is", e.State == NoticesState.Ours && w.Notes == 1, e.State + "");
		// a call, a bar that moves, something to answer without a receiver: this one still comes, from now on it is Windows'
		w.Receives = static p => p == "Zqx.Ask" ? null : new NoticeReceiver(Guid.Empty, "made up", false);
		foreach ((string program, string attributes, string more, NoticeWhy why) in new[]
		{
			("Zqx.Ring", "scenario=\"incomingCall\"", "", NoticeWhy.Rings),
			("Zqx.Ask", "", "<actions><action content=\"Yes\" arguments=\"y\"/></actions>", NoticeWhy.NeedsAnswer)
		})
		{
			w.Has(program, banner: 1);
			w.Told!();
			w.Go(20000.0);
			Sent s = w.Send(program, W + program, attributes: attributes, more: more);
			w.Go(3000.0);
			T.Check($"{program}: this one is ours and stays, the next are Windows'", w.Seen(p, s) == 1 && !s.Windows && p.Up.Find(u => u.Id == s.Id) is { Stays: true } && w.On(program) && e.Who(program) == new NoticeWho(NoticeOwner.Windows, why) && w.Kept.NoticesTraits.Contains(program + "=", StringComparison.Ordinal), $"{w.Seen(p, s)} {e.Who(program)}");
		}
	}
}
