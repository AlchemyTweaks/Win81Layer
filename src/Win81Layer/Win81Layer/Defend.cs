#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Win81Layer;

// What came of a change. The numbers are the exit codes of the helper.
internal enum DefendAnswer
{
	Done = 0,
	NotWorking = 10,   // another antivirus works here, or none
	Refused = 11,      // by our own rules
	NotAllowed = 12,   // Defender took it, or said no, and its list does not show it
	Unseen = 13,       // Defender does not show its list, so nobody can say
	Silent = 14,       // no answer
	Cancelled = 15,    // the user said no to Windows
	Bad = 16
}

// How a change or a question went. Why: what our rules or Defender say against it. List: the whole list afterwards, when it is shown.
// Had: what was left out already before us. Heard: the words of the answer arrived; without them nobody knows what there was before.
internal sealed record DefendSaid(DefendAnswer Answer, string Why = "", string[]? List = null, string[]? Had = null, bool Heard = true);

// Defender, as far as it is used here. The tests have one of their own: the real one is never asked to change anything in a test.
internal interface IDefend
{
	// Is it the antivirus that works on this PC, with its guard on?
	bool Works();

	// What is left out; null when it does not show that (without administrator rights it does not).
	string[]? List();

	// "" or what Defender said against it.
	string Change(bool add, string[] paths);
}

// "Leave out of Defender's checks": what is known of Defender, kept for some minutes so that a menu opens at once, and the changes.
// A change is only called done when Defender's own list shows it.
internal static class Defend
{
	internal const long KeptMs = 300000L;

	// Who gets no answer in this time gives up, and another may ask.
	internal static int GiveUpMs = 60000;

	private const string Ours_ = "defender.ours", Maybe_ = "defender.maybe", Back_ = "defender.setupback";

	internal static IDefend? Qa;

	// The tests: without rights, and with a helper of their own in the place of the real one.
	internal static bool? QaRights;

	internal static Func<string, string[], DefendSaid>? QaHelper;

	private static readonly object Gate = new object();

	private static volatile bool _works;

	private static long _at;

	private static long _since;   // somebody asks since then; 0: nobody

	private static int _turn;

	private static readonly List<Action> Waiting = new List<Action>();

	private static string[]? _list;   // the whole list, when it could be read

	private static long _listAt;

	private static bool Quiet => SettingsStore.ReadOnlyDiagnostics && !VmDiagnostics.Running;

	private static IDefend? Host => Qa ?? (Quiet ? null : new DefendReal());

	// Windows lets this process change it without asking.
	internal static bool HasRights => QaRights ?? (Qa != null || InteractiveProcessLauncher.Elevated);

	// For menus: what was seen last. Asked again on another thread when that is some minutes old.
	internal static bool Works
	{
		get
		{
			Look(null);
			return _works;
		}
	}

	// Has it answered at all since the launcher started?
	internal static bool Asked => _at != 0 || Host == null;

	// seen: on the thread that asks, when Defender has answered anew. (Not at all when what is known is new enough.)
	internal static void Look(Action? seen, bool anew = false)
	{
		IDefend? host = Host;
		if (host == null)
		{
			return;
		}
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		int turn;
		lock (Gate)
		{
			long now = Environment.TickCount64;
			bool asking = _since != 0 && now - _since < GiveUpMs;
			if (!asking && !anew && _at != 0 && now - _at < KeptMs)
			{
				return;
			}
			if (_since != 0 && !asking)
			{
				Waiting.Clear();   // (no answer ever came: whoever waited for it is not kept in memory for that)
			}
			if (seen != null)
			{
				Waiting.Add(() => ui.BeginInvoke(seen));
			}
			if (asking)
			{
				return;
			}
			_since = Math.Max(1L, now);
			turn = ++_turn;
		}
		bool rights = HasRights;
		Task.Run(delegate
		{
			bool works = false;
			string[]? list = null;
			try
			{
				works = host.Works();
				list = works && rights ? host.List() : null;
			}
			catch (Exception ex)
			{
				Logger.Log("Defender: " + (ex.InnerException ?? ex).Message);
			}
			Action[] all;
			lock (Gate)
			{
				if (turn != _turn)
				{
					return;   // (too late: another has asked since)
				}
				_works = works;
				if (!works)
				{
					_list = null;
				}
				Shown(list);
				(_since, _at) = (0L, Math.Max(1L, Environment.TickCount64));
				all = Waiting.ToArray();
				Waiting.Clear();
			}
			foreach (Action a in all)
			{
				a();
			}
		});
	}

	// ----- what is left out

	// What this launcher has added and not taken back.
	internal static string[] Ours => Kept(Ours_);

	// What this launcher has asked for and never heard of again: Defender may leave it out, and it may have done so before.
	internal static string[] Maybe => Kept(Maybe_);

	private static string[] Kept(string name) => (AppsKept.Get(name) ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);

	private static void Note(IEnumerable<string> ours, string name = Ours_)
	{
		string all = string.Join("|", ours.Distinct(StringComparer.OrdinalIgnoreCase));
		AppsKept.Set(name, all.Length == 0 ? null : all);
	}

	private static bool Has(IEnumerable<string> list, string path) => list.Contains(path, StringComparer.OrdinalIgnoreCase);

	// (inside Gate) The whole list was read.
	private static void Shown(string[]? list)
	{
		if (list != null)
		{
			(_list, _listAt) = (list, Environment.TickCount64);
		}
	}

	internal static bool? QaBySetup;

	private static bool? _bySetup;

	// Did the installation leave the launcher's own folder out, on the user's yes? It notes that beside what Windows had before.
	internal static bool BySetup => QaBySetup ?? (_bySetup ??= ReadNote());

	private static bool ReadNote()
	{
		try
		{
			string note = Path.Combine(Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd('\\')) ?? "", "before.json");
			return File.Exists(note) && Noted(File.ReadAllText(note));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	internal static bool Noted(string json)
	{
		try
		{
			using System.Text.Json.JsonDocument d = System.Text.Json.JsonDocument.Parse(json);
			return d.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object && d.RootElement.TryGetProperty("defender", out System.Text.Json.JsonElement e) && e.ValueKind == System.Text.Json.JsonValueKind.String && e.GetString() == "added";
		}
		catch (System.Text.Json.JsonException)
		{
			return false;
		}
	}

	// The list as Defender showed it last, or what we and the installation added when it shows nothing to this user. (Without rights
	// it is not read again by itself: after some minutes the old one says nothing about now.)
	internal static (string[] All, bool Whole) Known
	{
		get
		{
			lock (Gate)
			{
				if (_list is { } l && (HasRights || Environment.TickCount64 - _listAt < KeptMs))
				{
					return (l, true);
				}
			}
			string[] ours = Ours;
			return (BySetup && AppsKept.Get(Back_) == null && !Has(ours, PcSettingsWindow.LauncherFolder) ? ours.Append(PcSettingsWindow.LauncherFolder).ToArray() : ours, false);
		}
	}

	// The entry that leaves this out: itself, or the nearest folder above it. (The list has the real places. Where something really is
	// is only asked when a part of the way there is a link: a menu waits for this.)
	internal static string? By(string path)
	{
		string[] all = Known.All;
		return DefendRules.By(path, all) ?? (all.Length > 0 && DefendRules.Linked(path) ? DefendRules.By(DefendRules.Real(path), all) : null);
	}

	// ----- changing it

	// On the user's own click. In this process when it has the rights, otherwise in one of its own, before which Windows asks.
	// done: on the thread that asks.
	internal static void Change(bool add, string[] paths, Action<DefendSaid> done)
	{
		IDefend? host = Host;
		if (host == null)
		{
			return;   // (a test without a Defender of its own)
		}
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		bool here = HasRights;
		Task.Run(delegate
		{
			DefendSaid said;
			try
			{
				said = here ? Within(() => Do(host, add, paths, DefendPlaces.Here)) : Helped(add ? DefendHelper.Add : DefendHelper.Remove, paths);
			}
			catch (Exception ex)
			{
				said = new DefendSaid(DefendAnswer.Silent, (ex.InnerException ?? ex).Message, Heard: false);
			}
			ui.BeginInvoke((Action)delegate
			{
				Took(add, paths, said);
				Logger.Log($"Defender: {(add ? "left out" : "checked again")}, {paths.Length}: {said.Answer} {said.Why}");
				done(said);
			});
		});
	}

	// Defender may not answer at all: nobody waits longer for it here than for the helper.
	private static DefendSaid Within(Func<DefendSaid> ask)
	{
		Task<DefendSaid> asked = Task.Run(ask);
		return asked.Wait(GiveUpMs) ? asked.Result : new DefendSaid(DefendAnswer.Silent, Heard: false);
	}

	private static DefendSaid Helped(string what, string[] paths) => (QaHelper ?? DefendHelper.Ask)(what, paths);

	private static void Took(bool add, string[] paths, DefendSaid said)
	{
		lock (Gate)
		{
			Shown(said.List);
			if (said is { Answer: DefendAnswer.Done, List: null })
			{
				_list = null;   // (what we had of it is not true any more)
			}
			if (said.Answer == DefendAnswer.NotWorking)
			{
				_works = false;
			}
		}
		// What was left out before us is not ours. What is in the list now and was not before is, whatever the answer was.
		string[] had = said.Had ?? Array.Empty<string>();
		string[] fresh = paths.Where(p => !Has(had, p)).ToArray();
		if (!add)
		{
			if (said is { List: { } now, Answer: not DefendAnswer.Done })
			{
				Note(Ours.Where(p => !Has(paths, p) || Has(now, p)));   // (a part of it may have gone)
			}
			else if (said.Answer is DefendAnswer.Done or DefendAnswer.Unseen)
			{
				Note(Ours.Where(p => !Has(paths, p)));
				Note(Maybe.Where(p => !Has(paths, p)), Maybe_);
				if (Has(paths, PcSettingsWindow.LauncherFolder) || Has(paths, PcSettingsWindow.LauncherPlace))
				{
					AppsKept.Set(Back_, "1");   // (the note of the installation itself is not ours to write)
				}
			}
		}
		else if (said.List is { } list)
		{
			Note(Ours.Concat(fresh.Where(p => Has(list, p))));
		}
		// (without a list nobody knows what was there before us, also when Defender took it: it is noted as perhaps ours, which Uninstall
		// names and leaves alone)
		else if (said.Answer is DefendAnswer.Done or DefendAnswer.Unseen or DefendAnswer.Silent)
		{
			Note(Maybe.Concat(paths.Where(p => !Has(Ours, p))), Maybe_);
		}
		if (said.List != null)
		{
			Settle(said.List);
		}
	}

	// The list is there: what is not in it was never taken.
	private static void Settle(string[] list)
	{
		if (Maybe is { Length: > 0 } maybe)
		{
			Note(maybe.Where(p => Has(list, p) && !Has(Ours, p)), Maybe_);
		}
		if (Has(list, PcSettingsWindow.LauncherFolder))
		{
			AppsKept.Set(Back_, null);   // (an installation after that has left it out again)
		}
	}

	// The whole list, for the page in PC settings. Without rights Windows asks first.
	internal static void ReadAll(Action<DefendAnswer> done)
	{
		IDefend? host = Host;
		if (host == null)
		{
			return;
		}
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		bool here = HasRights;
		Task.Run(delegate
		{
			DefendSaid said = new DefendSaid(DefendAnswer.Silent);
			try
			{
				said = here ? Within(() => Seen(host)) : Helped(DefendHelper.Read, Array.Empty<string>());
			}
			catch (Exception ex)
			{
				Logger.Log("Defender: " + (ex.InnerException ?? ex).Message);
			}
			ui.BeginInvoke((Action)delegate
			{
				lock (Gate)
				{
					Shown(said.List);
				}
				if (said.List != null)
				{
					Settle(said.List);
				}
				done(said is { Answer: DefendAnswer.Done, List: null } ? DefendAnswer.Unseen : said.Answer);
			});
		});
	}

	internal static DefendSaid Seen(IDefend host)
	{
		if (!host.Works())
		{
			return new DefendSaid(DefendAnswer.NotWorking);
		}
		string[]? list = host.List();
		return new DefendSaid(list == null ? DefendAnswer.Unseen : DefendAnswer.Done, List: list);
	}

	// The change itself, where the rights are. The rules are asked here again, also for where a link leads: this is the last place
	// before Defender.
	internal static DefendSaid Do(IDefend host, bool add, string[] paths, DefendPlaces places)
	{
		if (paths.Length == 0)
		{
			return new DefendSaid(DefendAnswer.Bad);
		}
		if (add && paths.Select(p => DefendRules.Why(p, places, mounted: _ => false) ?? DefendRules.Why(DefendRules.Real(p), places)).FirstOrDefault(w => w != null) is { } no)
		{
			return new DefendSaid(DefendAnswer.Refused, no);
		}
		if (add && !host.Works())
		{
			return new DefendSaid(DefendAnswer.NotWorking);
		}
		// Taking back is tried in any case: with its guard off Defender still keeps its list, and the list says how it went.
		string[] had;
		string said;
		try
		{
			had = host.List()?.Where(l => Has(paths, l)).ToArray() ?? Array.Empty<string>();
			said = host.Change(add, paths);
		}
		catch (Exception ex) when (!add && !host.Works())
		{
			return new DefendSaid(DefendAnswer.NotWorking, (ex.InnerException ?? ex).Message);
		}
		string[]? list = null;
		bool so = false, failed = false;
		try
		{
			list = After(host, add, paths, out so);
		}
		catch (Exception ex)
		{
			failed = true;
			said = said.Length > 0 ? said : (ex.InnerException ?? ex).Message;
		}
		if (so)
		{
			return new DefendSaid(DefendAnswer.Done, "", list, had);
		}
		if (list == null && !failed)
		{
			return new DefendSaid(said.Length > 0 ? DefendAnswer.NotAllowed : DefendAnswer.Unseen, said, null, had);
		}
		if (!add)
		{
			return new DefendSaid(failed ? host.Works() ? DefendAnswer.Silent : DefendAnswer.NotWorking : DefendAnswer.NotAllowed, said, list, had);
		}
		// It did not go as it was asked. What Defender took of it all the same, or takes a moment later, goes back.
		string[] fresh = paths.Where(p => !Has(had, p)).ToArray();
		if (fresh.Length > 0)
		{
			try
			{
				host.Change(false, fresh);
				list = After(host, false, fresh, out _);
			}
			catch (Exception)
			{
				list = null;
			}
		}
		return new DefendSaid(list == null ? DefendAnswer.Silent : DefendAnswer.NotAllowed, said, list, had);
	}

	// The list after a change; it can be a moment behind. so: it shows what was wanted.
	private static string[]? After(IDefend host, bool add, string[] paths, out bool so)
	{
		string[]? list = null;
		so = false;
		for (int i = 0; i < 6 && !so; i++)
		{
			if (i > 0)
			{
				System.Threading.Thread.Sleep(Qa != null ? 5 : 250);
			}
			list = host.List();
			if (list == null)
			{
				break;
			}
			so = paths.All(p => Has(list, p) == add);
		}
		return list;
	}

	// Everything the launcher added, for the uninstaller (which has the rights). What is done is no longer noted.
	internal static string PutBack()
	{
		string[] ours = Ours, maybe = Maybe;
		if (ours.Length + maybe.Length == 0)
		{
			return "never changed";
		}
		IDefend host = Host ?? throw new InvalidOperationException("not in a test");
		string[]? list = null;
		if (ours.Length > 0)
		{
			DefendSaid said = Do(host, add: false, ours, DefendPlaces.Here);
			if (said.Answer != DefendAnswer.Done)
			{
				throw new InvalidOperationException((said.Answer == DefendAnswer.NotWorking ? "Defender does not work here now" : "Defender did not take it") + (said.Why.Length > 0 ? " (" + said.Why + ")" : "") + ": " + string.Join(", ", ours.Concat(maybe)));
			}
			Note(Array.Empty<string>());
			list = said.List;
		}
		else
		{
			try
			{
				list = host.List();
			}
			catch (Exception ex)
			{
				Logger.Log("Defender: " + (ex.InnerException ?? ex).Message);
			}
		}
		// (perhaps it was the user's own before us: that is not ours to take away, only to say)
		if (list != null)
		{
			Settle(list);
		}
		if (Maybe is { Length: > 0 } left)
		{
			throw new InvalidOperationException("perhaps added here, and left as it is because nobody can say: " + string.Join(", ", left));
		}
		return ours.Length + " checked again";
	}

	internal static void QaReset()
	{
		lock (Gate)
		{
			(_works, _at, _since, _list) = (false, 0L, 0L, null);
			_turn++;
		}
		foreach (string name in new[] { Ours_, Maybe_, Back_ })
		{
			AppsKept.Set(name, null);
		}
	}

	// The tests: as if this much time had gone by.
	internal static void QaLater(long ms)
	{
		lock (Gate)
		{
			(_at, _listAt, _since) = (_at == 0 ? 0 : _at - ms, _listAt - ms, _since == 0 ? 0 : _since - ms);
		}
	}

	internal static int QaWaiting => Waiting.Count;
}

// The folders that are never left out as a whole, each with both of its names when it was moved with a link: where it is called and
// where it really is.
internal sealed record DefendPlaces(string[] Windows, string[] Profiles, (string Path, string Name)[] Whole)
{
	internal static DefendPlaces Of(string windows, string profiles, IEnumerable<(string Path, string Name)> whole, Func<string, string> real)
	{
		string[] Both(string p) => new[] { DefendRules.Plain(p), real(p) }.Where(x => x.Length > 3).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
		return new DefendPlaces(Both(windows), Both(profiles), whole.Where(w => w.Path.Length > 3).SelectMany(w => Both(w.Path).Select(x => (x, w.Name))).Distinct().ToArray());
	}

	private static DefendPlaces? _here;

	internal static DefendPlaces Here => _here ??= Read();

	private static DefendPlaces Read()
	{
		static string At(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
		string profile = At(Environment.SpecialFolder.UserProfile);
		List<(string, string)> all = new List<(string, string)>
		{
			(At(Environment.SpecialFolder.ProgramFiles), "Program Files"), (At(Environment.SpecialFolder.ProgramFilesX86), "Program Files (x86)"), (At(Environment.SpecialFolder.CommonApplicationData), "ProgramData"),
			(profile, "Your user folder"), (KnownDownloads(profile), "Downloads"), (Path.Combine(profile, "Downloads"), "Downloads"),
			(At(Environment.SpecialFolder.DesktopDirectory), "Desktop"), (Path.Combine(profile, "Desktop"), "Desktop"), (At(Environment.SpecialFolder.CommonDesktopDirectory), "Desktop"),
			(At(Environment.SpecialFolder.MyDocuments), "Documents"), (Path.Combine(profile, "Documents"), "Documents"),
			(At(Environment.SpecialFolder.LocalApplicationData), "AppData"), (At(Environment.SpecialFolder.ApplicationData), "AppData"),
			(Path.GetTempPath(), "Temp"), (Path.Combine(At(Environment.SpecialFolder.LocalApplicationData), "Temp"), "Temp")
		};
		return Of(At(Environment.SpecialFolder.Windows), Path.GetDirectoryName(profile) ?? "", all, DefendRules.Real);
	}

	private static string KnownDownloads(string profile)
	{
		try
		{
			return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders", "{374DE290-123F-4565-9164-39C4925E467B}", null) is string s ? Environment.ExpandEnvironmentVariables(s) : Path.Combine(profile, "Downloads");
		}
		catch (Exception)
		{
			return Path.Combine(profile, "Downloads");
		}
	}
}
