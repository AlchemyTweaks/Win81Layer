#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Win81Layer;

// What to change on the taskbar and in Start, from what was learned (Habits). Nothing here acts by itself unless the user
// chose that: the settings page shows each change with its reason, and the pins as they were are kept, so everything goes
// back with one click.
internal static class HabitAdvice
{
	internal enum Move
	{
		ToBar,
		OffBar,
		ToStart,
		OffStart
	}

	// Id: "bar+exe:slack.exe"; Path: the program's (or the pin's) launch path.
	internal sealed record Change(Move Move, string Id, string Path, string Name, string Why);

	internal sealed class Plan
	{
		internal List<PinnedApp> Bar = new List<PinnedApp>();

		internal List<string> Start = new List<string>();

		internal List<Change> Changes = new List<Change>();

		internal bool BarOrder;

		internal bool Any => Changes.Count > 0 || BarOrder;
	}

	internal const int BarMost = 10;

	internal const int StartMost = 12;

	private const int RestDays = 15;

	// Everything the advice needs, so the tests can hand over their own.
	internal sealed record Facts(Habits.Book Book, Habits.Shelf Shelf, List<PinnedApp> Bar, List<string> Start, Func<string, (int Count, long Last)> Starts, DateTime Now);

	internal static Facts? QaFacts;

	internal static Facts Live()
	{
		return new Facts(Habits.Ask(b => Habits.Read(JsonSerializer.Serialize(b))!), Habits.Programs, TaskbarPins.Load(),
			new List<string>(SettingsStore.FastSnapshot.Win7StartMenuPins ?? new List<string>()), Win7StartMenu.StartsOf, DateTime.Now);
	}

	private static double Share(Habits.Book b, Habits.Entry e) => e.Used / Math.Max(1.0, b.Used);

	private static bool IsExplorer(PinnedApp p) => Habits.KeyFor(p) == "app:microsoft.windows.explorer";

	// A pin nobody touched for three weeks of use (or never, once that much is known).
	private static bool Resting(Facts f, PinnedApp p, int days)
	{
		string? key = Habits.KeyFor(p);
		if (key == null || IsExplorer(p) || f.Book.Seen < days)
		{
			return false;
		}
		return !f.Book.Apps.TryGetValue(key, out Habits.Entry? e) || f.Book.Seen - e.At >= days;
	}

	private static string Often(double share) => share >= 0.85 ? "You use it every day" : share >= 0.6 ? "You use it most days" : "You use it often";

	private static double StartScore(Facts f, string path)
	{
		(int count, long last) = f.Starts(path);
		double days = Math.Max(0.0, (f.Now.ToUniversalTime().Ticks - last) / (double)TimeSpan.TicksPerDay);
		double score = count * Math.Pow(0.5, days / 60.0);
		if (f.Shelf.KeyOf.TryGetValue(path, out string? key) && f.Book.Apps.TryGetValue(key, out Habits.Entry? e))
		{
			score += 10.0 * Share(f.Book, e);
		}
		return score;
	}

	// The single changes worth proposing now, the most useful first. The ones the user put away stay away.
	internal static List<Change> Suggest(Facts f)
	{
		List<Change> list = new List<Change>();
		if (f.Book.Seen < Habits.EnoughDays || f.Shelf.ByKey.Count == 0)   // nothing is said before the list of programs is there
		{
			return list;
		}
		HashSet<string> onBar = new HashSet<string>(f.Bar.Select(Habits.KeyFor).OfType<string>(), StringComparer.Ordinal);
		foreach ((string key, Habits.Entry e) in f.Book.Apps.OrderByDescending(a => a.Value.Turns))
		{
			if (!onBar.Contains(key) && f.Bar.Count + list.Count < BarMost && e.Used >= 4.0 && Share(f.Book, e) >= 0.5 && f.Shelf.ByKey.TryGetValue(key, out AppEntry? a))
			{
				list.Add(new Change(Move.ToBar, "bar+" + key, a.LaunchPath, a.Name, Often(Share(f.Book, e))));
			}
		}
		foreach (PinnedApp p in f.Bar.Where(p => Resting(f, p, 21)))
		{
			list.Add(new Change(Move.OffBar, "bar-" + Habits.KeyFor(p), p.LaunchPath, p.Name, "Not used for weeks. It stays in Start"));
		}
		HashSet<string> inStart = new HashSet<string>(f.Start, StringComparer.OrdinalIgnoreCase);
		foreach (AppEntry a in f.Shelf.ByKey.Values.Where(a => !inStart.Contains(a.LaunchPath)).Select(a => (App: a, Score: StartScore(f, a.LaunchPath))).Where(a => a.Score >= 6.0).OrderByDescending(a => a.Score).Select(a => a.App))
		{
			string key = f.Shelf.KeyOf[a.LaunchPath];
			if (!onBar.Contains(key) && !list.Any(c => c.Id.EndsWith("+" + key, StringComparison.Ordinal)) && f.Start.Count < StartMost + StartBoardLine)
			{
				list.Add(new Change(Move.ToStart, "start+" + key, a.LaunchPath, a.Name, "You start it often"));
			}
		}
		list.RemoveAll(c => f.Book.Quiet.ContainsKey(c.Id));
		return list.Take(4).ToList();
	}

	private const int StartBoardLine = 6;

	// The whole arrangement at once: the taskbar holds what is used on most days, the most used first after File Explorer;
	// Start holds two lines of what is started now and then. What leaves the taskbar goes to Start.
	internal static Plan Arrange(Facts f)
	{
		Plan plan = new Plan();
		if (f.Book.Seen < Habits.EnoughDays || f.Shelf.ByKey.Count == 0)   // nothing is said before the list of programs is there
		{
			plan.Bar.AddRange(f.Bar);
			plan.Start.AddRange(f.Start);
			return plan;
		}
		double Turns(string? key) => key != null && f.Book.Apps.TryGetValue(key, out Habits.Entry? e) ? e.Turns : 0.0;
		bool Rare(PinnedApp p) => !IsExplorer(p) && Habits.KeyFor(p) is string k && f.Book.Seen >= RestDays && f.Book.Apps.TryGetValue(k, out Habits.Entry? e) && Share(f.Book, e) < 0.25 && e.Turns < 5.0;
		List<PinnedApp> leaving = f.Bar.Where(p => Resting(f, p, RestDays) || Rare(p)).ToList();
		List<PinnedApp> bar = f.Bar.Except(leaving).ToList();
		HashSet<string> onBar = new HashSet<string>(bar.Select(Habits.KeyFor).OfType<string>(), StringComparer.Ordinal);
		foreach ((string key, Habits.Entry e) in f.Book.Apps.OrderByDescending(a => a.Value.Turns))
		{
			if (bar.Count < BarMost && !onBar.Contains(key) && e.Used >= 3.0 && Share(f.Book, e) >= 0.4 && f.Shelf.ByKey.TryGetValue(key, out AppEntry? a))
			{
				onBar.Add(key);
				bar.Add(PinOf(a));
				plan.Changes.Add(new Change(Move.ToBar, "bar+" + key, a.LaunchPath, a.Name, Often(Share(f.Book, e))));
			}
		}
		foreach (PinnedApp p in leaving)
		{
			plan.Changes.Add(new Change(Move.OffBar, "bar-" + Habits.KeyFor(p), p.LaunchPath, p.Name, "Hardly used. It goes to Start"));
		}
		plan.Bar = bar.OrderBy(p => IsExplorer(p) ? 0 : 1).ThenByDescending(p => Turns(Habits.KeyFor(p))).ToList();
		plan.BarOrder = !plan.Bar.Where(f.Bar.Contains).SequenceEqual(f.Bar.Where(plan.Bar.Contains));

		// Start. The launcher's own entries (PC settings) and programs this PC does not list are left where they are.
		string? KeyOf(string path) => f.Shelf.KeyOf.TryGetValue(path, out string? k) ? k : null;
		List<string> own = f.Start.Where(p => KeyOf(p) == null).ToList();
		List<string> kept = f.Start.Where(p => KeyOf(p) is string k && !onBar.Contains(k) && (StartScore(f, p) >= 0.75 || f.Book.Quiet.ContainsKey("start-" + k))).ToList();
		List<string> put = leaving.Select(p => Habits.KeyFor(p)).OfType<string>().Select(k => f.Shelf.ByKey.TryGetValue(k, out AppEntry? a) ? a.LaunchPath : null).OfType<string>()
			.Where(p => !kept.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
		HashSet<string> have = new HashSet<string>(kept.Concat(put).Select(KeyOf).OfType<string>(), StringComparer.Ordinal);
		List<string> more = f.Shelf.ByKey.Where(a => !have.Contains(a.Key) && !onBar.Contains(a.Key))
			.Select(a => (Path: a.Value.LaunchPath, Score: StartScore(f, a.Value.LaunchPath))).Where(a => a.Score >= 4.0).OrderByDescending(a => a.Score)
			.Take(Math.Max(0, StartMost - own.Count - kept.Count - put.Count)).Select(a => a.Path).ToList();
		plan.Start = kept.Concat(more).OrderByDescending(p => StartScore(f, p)).Concat(put).Concat(own).ToList();
		foreach (string p in more.Concat(put).Where(p => !f.Start.Contains(p, StringComparer.OrdinalIgnoreCase)))
		{
			plan.Changes.Add(new Change(Move.ToStart, "start+" + KeyOf(p), p, NameOf(f.Shelf, p), put.Contains(p) ? "From the taskbar" : "You start it often"));
		}
		foreach (string p in f.Start.Where(p => !plan.Start.Contains(p, StringComparer.OrdinalIgnoreCase)))
		{
			plan.Changes.Add(new Change(Move.OffStart, "start-" + KeyOf(p), p, NameOf(f.Shelf, p), KeyOf(p) is string k && onBar.Contains(k) ? "It is on the taskbar" : "Not started for a long time"));
		}
		return plan;
	}

	private static string NameOf(Habits.Shelf shelf, string path)
	{
		return shelf.KeyOf.TryGetValue(path, out string? k) && shelf.ByKey.TryGetValue(k, out AppEntry? a) ? a.Name : path.Substring(path.LastIndexOf('\\') + 1);
	}

	private static PinnedApp PinOf(AppEntry a) => new PinnedApp { Name = a.Name, LaunchPath = a.LaunchPath, Aumid = a.AppId };

	// ----- carrying it out (UI thread)

	internal static Action? StartPinsChanged;

	internal sealed class Before
	{
		public List<PinnedApp> Bar { get; set; } = new List<PinnedApp>();

		public List<string> Start { get; set; } = new List<string>();

		public DateTime At { get; set; }
	}

	private static readonly string BeforePath = Path.Combine(Path.GetDirectoryName(Habits.FilePath)!, "habits-before.json");

	internal static DateTime? CanPutBack
	{
		get
		{
			try
			{
				return !SettingsStore.ReadOnlyDiagnostics && File.Exists(BeforePath) ? File.GetLastWriteTime(BeforePath) : null;
			}
			catch
			{
				return null;
			}
		}
	}

	// The pins as they are now are kept first; without that nothing is changed.
	private static bool Write(List<PinnedApp> bar, List<string> start, string why, bool keep)
	{
		if (SettingsStore.ReadOnlyDiagnostics || TaskbarWindow.AnyPinDragActive)
		{
			return false;
		}
		List<PinnedApp> was = TaskbarPins.Load();
		if (TaskbarPins.LoadWasDegraded)
		{
			return false;
		}
		try
		{
			if (keep)
			{
				string json = JsonSerializer.Serialize(new Before { Bar = was, Start = new List<string>(SettingsStore.FastSnapshot.Win7StartMenuPins ?? new List<string>()), At = DateTime.Now });
				File.WriteAllText(BeforePath + ".tmp", json);
				File.Move(BeforePath + ".tmp", BeforePath, overwrite: true);
			}
			if (!TaskbarPins.Save(bar, why))
			{
				return false;
			}
			TaskbarWindow.ReloadPins();
			SettingsStore.Update(delegate(AppSettings x) { x.Win7StartMenuPins = new List<string>(start); });
			StartPinsChanged?.Invoke();
			Logger.Log($"Habits: {why}: taskbar [{string.Join(", ", bar.Select(p => p.Name))}], Start {start.Count} pins");
			return true;
		}
		catch (Exception ex)
		{
			Logger.Log("Habits: " + why + " failed: " + ex.Message);
			return false;
		}
	}

	internal static bool Apply(Plan plan)
	{
		if (!plan.Any || !Write(plan.Bar, plan.Start, "arranged by use", keep: true))
		{
			return false;
		}
		Habits.Tell(b => Settle(b, plan));
		return true;
	}

	// What just moved from the taskbar to Start is not proposed for removal there for a while, used or not.
	internal static void Settle(Habits.Book b, Plan plan)
	{
		foreach (Change c in plan.Changes.Where(c => c.Move == Move.OffBar))
		{
			b.Quiet["start-" + c.Id.Substring(4)] = b.Seen + 45;
		}
	}

	internal static bool Apply(Change c)
	{
		List<PinnedApp> bar = TaskbarPins.Load();
		List<string> start = new List<string>(SettingsStore.FastSnapshot.Win7StartMenuPins ?? new List<string>());
		Edit(c, bar, start, Habits.Programs);
		return Write(bar, start, c.Move + " " + c.Name, keep: true);
	}

	internal static void Edit(Change c, List<PinnedApp> bar, List<string> start, Habits.Shelf shelf)
	{
		AppEntry? app = shelf.KeyOf.TryGetValue(c.Path, out string? key) && shelf.ByKey.TryGetValue(key, out AppEntry? a) ? a : null;
		switch (c.Move)
		{
		case Move.ToBar when app != null:
			bar.Add(PinOf(app));
			start.RemoveAll(p => string.Equals(p, app.LaunchPath, StringComparison.OrdinalIgnoreCase));
			break;
		case Move.OffBar:
			PinnedApp? pin = bar.FirstOrDefault(p => p.LaunchPath == c.Path && p.Name == c.Name);
			if (pin != null)
			{
				bar.Remove(pin);
				if (Habits.KeyFor(pin) is string k && shelf.ByKey.TryGetValue(k, out AppEntry? same) && !start.Contains(same.LaunchPath, StringComparer.OrdinalIgnoreCase))
				{
					start.Add(same.LaunchPath);
				}
			}
			break;
		case Move.ToStart:
			start.Add(c.Path);
			break;
		case Move.OffStart:
			start.RemoveAll(p => string.Equals(p, c.Path, StringComparison.OrdinalIgnoreCase));
			break;
		}
	}

	internal static bool PutBack()
	{
		try
		{
			Before? b = JsonSerializer.Deserialize<Before>(File.ReadAllText(BeforePath));
			// what is there now becomes the "before", so putting back can be undone too
			if (b == null || !Write(b.Bar, b.Start, "put back as it was", keep: true))
			{
				return false;
			}
			// that was a no: the same changes are not proposed again for a while
			Suggest(Live()).ForEach(NotNow);
			return true;
		}
		catch (Exception ex)
		{
			Logger.Log("Habits: not put back: " + ex.Message);
			return false;
		}
	}

	internal static void NotNow(Change c) => Habits.Tell(b => b.Quiet[c.Id] = b.Seen + 45);

	// Once a day while the PC rests, when the user chose "By itself": one change, never the order.
	private static int _autoDay = -1;

	internal static void Idle()
	{
		int day = Habits.DayOf(DateTime.Now);
		if (_autoDay == day || !Habits.On || SettingsStore.ReadOnlyDiagnostics || SettingsStore.FastSnapshot.HabitPins != "Auto")
		{
			return;
		}
		_autoDay = day;
		if (Suggest(Live()).FirstOrDefault() is Change c)
		{
			Apply(c);
		}
	}

	// A file of habits brought from elsewhere (habits-import.json beside the others) is taken over once, and the pins are
	// arranged from it.
	internal static string ImportPath => Path.Combine(Path.GetDirectoryName(Habits.FilePath)!, "habits-import.json");

	internal static void TakeImport()
	{
		string path = ImportPath;
		if (SettingsStore.ReadOnlyDiagnostics || !File.Exists(path) || Habits.Programs.ByKey.Count == 0)
		{
			return;
		}
		try
		{
			Habits.Book? book = Habits.Read(File.ReadAllText(path));
			if (book != null)
			{
				Habits.Use(book);
				Habits.Tell(_ => { });
				Plan plan = Arrange(Live());
				Logger.Log("Habits: imported " + book.Apps.Count + " programs, " + book.Seen + " days; " + string.Join("; ", plan.Changes.Select(c => c.Move + " " + c.Name)));
				Apply(plan);
			}
			File.Move(path, path + ".done", overwrite: true);
		}
		catch (Exception ex)
		{
			Logger.Log("Habits: import failed: " + ex.Message);
		}
	}
}
