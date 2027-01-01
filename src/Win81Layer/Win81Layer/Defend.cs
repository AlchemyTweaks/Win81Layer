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
// Had: what was left out already before us.
internal sealed record DefendSaid(DefendAnswer Answer, string Why = "", string[]? List = null, string[]? Had = null);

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

	private const string Ours_ = "defender.ours";

	internal static IDefend? Qa;

	private static readonly object Gate = new object();

	private static volatile bool _works;

	private static long _at;

	private static bool _asking;

	private static readonly List<Action> Waiting = new List<Action>();

	private static string[]? _list;   // the whole list, when it could be read

	private static bool Quiet => SettingsStore.ReadOnlyDiagnostics && !VmDiagnostics.Running;

	private static IDefend? Host => Qa ?? (Quiet ? null : new DefendReal());

	// Windows lets this process change it without asking.
	internal static bool HasRights => Qa != null || InteractiveProcessLauncher.Elevated;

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
		lock (Gate)
		{
			if (!_asking && !anew && _at != 0 && Environment.TickCount64 - _at < KeptMs)
			{
				return;
			}
			if (seen != null)
			{
				Waiting.Add(() => ui.BeginInvoke(seen));
			}
			if (_asking)
			{
				return;
			}
			_asking = true;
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
				_works = works;
				_list = list ?? (works ? _list : null);
				(_asking, _at) = (false, Math.Max(1L, Environment.TickCount64));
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
	internal static string[] Ours => (AppsKept.Get(Ours_) ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);

	private static void Note(IEnumerable<string> ours)
	{
		string all = string.Join("|", ours.Distinct(StringComparer.OrdinalIgnoreCase));
		AppsKept.Set(Ours_, all.Length == 0 ? null : all);
	}

	// Did the installation leave the launcher's own folder out, on the user's yes? It notes that beside what Windows had before.
	internal static bool BySetup
	{
		get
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

	// The list as Defender showed it last, or what we added when it shows nothing to this user.
	internal static (string[] All, bool Whole) Known
	{
		get
		{
			lock (Gate)
			{
				return _list is { } l ? (l, true) : (Ours, false);
			}
		}
	}

	// The entry that leaves this out: itself, or the nearest folder above it.
	internal static string? By(string path) => DefendRules.By(path, Known.All);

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
				said = here ? Do(host, add, paths, DefendPlaces.Here) : DefendHelper.Ask(add ? DefendHelper.Add : DefendHelper.Remove, paths);
			}
			catch (Exception ex)
			{
				said = new DefendSaid(DefendAnswer.Silent, (ex.InnerException ?? ex).Message);
			}
			ui.BeginInvoke((Action)delegate
			{
				Took(add, paths, said);
				Logger.Log($"Defender: {(add ? "left out" : "checked again")}, {paths.Length}: {said.Answer} {said.Why}");
				done(said);
			});
		});
	}

	private static void Took(bool add, string[] paths, DefendSaid said)
	{
		lock (Gate)
		{
			_list = said.List ?? _list;
			if (said.Answer == DefendAnswer.NotWorking)
			{
				_works = false;
			}
		}
		if (said.Answer is DefendAnswer.Done or DefendAnswer.Unseen)
		{
			// (what was left out before us is not ours)
			string[] had = said.Had ?? Array.Empty<string>();
			Note(add ? Ours.Concat(paths.Where(p => !had.Contains(p, StringComparer.OrdinalIgnoreCase))) : Ours.Where(p => !paths.Contains(p, StringComparer.OrdinalIgnoreCase)));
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
				said = here ? Seen(host) : DefendHelper.Ask(DefendHelper.Read, Array.Empty<string>());
			}
			catch (Exception ex)
			{
				Logger.Log("Defender: " + (ex.InnerException ?? ex).Message);
			}
			ui.BeginInvoke((Action)delegate
			{
				lock (Gate)
				{
					_list = said.List ?? _list;
				}
				done(said.Answer);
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
		if (add && paths.Select(p => DefendRules.Why(p, places) ?? DefendRules.Why(DefendRules.Real(p), places)).FirstOrDefault(w => w != null) is { } no)
		{
			return new DefendSaid(DefendAnswer.Refused, no);
		}
		if (!host.Works())
		{
			return new DefendSaid(DefendAnswer.NotWorking);
		}
		string[] had = host.List()?.Where(l => paths.Contains(l, StringComparer.OrdinalIgnoreCase)).ToArray() ?? Array.Empty<string>();
		string said = host.Change(add, paths);
		string[]? list = null;
		for (int i = 0; i < 6; i++)
		{
			// (the list can be a moment behind)
			if (i > 0)
			{
				System.Threading.Thread.Sleep(Qa != null ? 5 : 250);
			}
			list = host.List();
			if (list == null)
			{
				return new DefendSaid(said.Length > 0 ? DefendAnswer.NotAllowed : DefendAnswer.Unseen, said, null, had);
			}
			if (paths.All(p => list.Contains(p, StringComparer.OrdinalIgnoreCase) == add))
			{
				return new DefendSaid(DefendAnswer.Done, "", list, had);
			}
		}
		return new DefendSaid(DefendAnswer.NotAllowed, said, list, had);
	}

	// Everything the launcher added, for the uninstaller (which has the rights). What is done is no longer noted.
	internal static string PutBack()
	{
		string[] ours = Ours;
		if (ours.Length == 0)
		{
			return "never changed";
		}
		IDefend host = Host ?? throw new InvalidOperationException("not in a test");
		DefendSaid said = Do(host, add: false, ours, DefendPlaces.Here);
		if (said.Answer != DefendAnswer.Done)
		{
			throw new InvalidOperationException((said.Answer == DefendAnswer.NotWorking ? "Defender does not work here now" : "Defender did not take it") + (said.Why.Length > 0 ? " (" + said.Why + ")" : "") + ": " + string.Join(", ", ours));
		}
		Note(Array.Empty<string>());
		return ours.Length + " checked again";
	}

	internal static void QaReset()
	{
		lock (Gate)
		{
			(_works, _at, _asking, _list) = (false, 0L, false, null);
		}
		AppsKept.Set(Ours_, null);
	}
}

// The folders that are never left out as a whole.
internal sealed record DefendPlaces(string Windows, string Profiles, (string Path, string Name)[] Whole)
{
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
		return new DefendPlaces(At(Environment.SpecialFolder.Windows), Path.GetDirectoryName(profile) ?? "", all.Where(p => p.Item1.Length > 3).Select(p => (DefendRules.Plain(p.Item1), p.Item2)).Distinct().ToArray());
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
