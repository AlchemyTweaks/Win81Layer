#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Win81Layer;

// What Start does with the habits (Habits): suggestions that fit the hour and the program in front, one row that opens
// the usual programs, and the search result these letters meant the last times.
public partial class Win7StartMenu
{
    private Func<string, bool>? _qaIsOpen;   // set by the look test, which feeds habits of its own

    private bool Learned => Look.Premium && Habits.On && (!_qa || _qaIsOpen != null);

    internal static (int Count, long Last) StartsOf(string path) => (UsageStore.Count(path), UsageStore.LastUsed(path));

    private HashSet<string> BarKeys()
    {
        return new HashSet<string>(_qa ? Enumerable.Empty<string>() : TaskbarPins.Load().Select(Habits.KeyFor).OfType<string>(), StringComparer.Ordinal);
    }

    // Programs of this hour first: how often it is used around now, whether it tends to follow the program that was in
    // front, and how often it was started lately. What stands on the taskbar or in the pins above is not repeated.
    private List<AppEntry> HabitPrograms(List<AppEntry> apps, HashSet<string> pinPaths, HashSet<string> hidden, int max)
    {
        if (max <= 0)
        {
            return new List<AppEntry>();
        }
        Habits.Shelf shelf = Habits.Programs;
        HashSet<string> bar = BarKeys();
        string? front = Habits.Front;
        DateTime at = DateTime.Now;
        long now = DateTime.UtcNow.Ticks;
        List<(AppEntry App, double Score)> found = new List<(AppEntry App, double Score)>();
        foreach (AppEntry a in apps)
        {
            if (pinPaths.Contains(a.LaunchPath) || hidden.Contains(a.LaunchPath) || IsExcludedFromRecent(a.Name))
            {
                continue;
            }
            double score = 0.0;
            if (shelf.KeyOf.TryGetValue(a.LaunchPath, out string? key))
            {
                if (bar.Contains(key) || (shelf.ByKey.TryGetValue(key, out AppEntry? main) && !ReferenceEquals(main, a) && main.LaunchPath != a.LaunchPath))
                {
                    continue;
                }
                score = 1.5 * Habits.Chance(key, at) + Habits.Follows(front, key);
            }
            (int count, long last) = UsageOf(a.LaunchPath);
            if (count > 0)
            {
                double starts = RecentScore(count, last, now) * (_qa ? 1.0 : UsageStore.TimeOfDayBoost(a.LaunchPath, now));
                score += starts / (starts + 4.0);
            }
            if (score >= 0.12)
            {
                found.Add((a, score));
            }
        }
        return found.OrderByDescending(f => f.Score).ThenBy(f => f.App.Name, StringComparer.CurrentCultureIgnoreCase).Take(max).Select(f => f.App).ToList();
    }

    // "Open the usual 3": the programs in use at this hour on most days that have no window yet. Only with two or more.
    private W7Row? UsualRow()
    {
        List<(string Name, Action Open)> usual = new List<(string Name, Action Open)>();
        List<PinnedApp> pins = _qa ? new List<PinnedApp>() : TaskbarPins.Load();
        foreach (string key in Habits.Usual(DateTime.Now))
        {
            if (_qaIsOpen != null ? _qaIsOpen(key) : Habits.IsOpen(key))
            {
                continue;
            }
            PinnedApp? pin = pins.FirstOrDefault(p => Habits.KeyFor(p) == key);
            Habits.Programs.ByKey.TryGetValue(key, out AppEntry? app);
            if (pin == null && app == null)
            {
                continue;
            }
            usual.Add((app?.Name ?? pin!.Name, pin != null ? () => TaskbarPins.LaunchPin(pin) : () => LaunchCore(app!, asAdmin: false)));
        }
        if (usual.Count < 2)
        {
            return null;
        }
        W7Row row = new W7Row(W7Row.Kind.Program36, onGlass: false)
        {
            Tag = "w7:usual",
            ToolTipFactory = W7ToolTip
        };
        row.SetText("Open the usual " + usual.Count, string.Join(", ", usual.Select(u => u.Name)));
        TextBlock glyph = new TextBlock { Text = "\uE8A7", FontFamily = IconFont, FontSize = 18.0 };
        glyph.SetResourceReference(TextBlock.ForegroundProperty, "W7.Ink");
        row.SetGlyph(glyph, 17.0);
        row.OnActivate = delegate
        {
            LaunchAndClose("the usual " + usual.Count, delegate { Act("usual " + string.Join(", ", usual.Select(u => u.Name)), delegate { OpenAll(usual.Select(u => u.Open).ToList()); }); });
        };
        WireRow(row);
        return row;
    }

    // One after the other: they start faster than all at once, and the last one is the one in front.
    private void OpenAll(List<Action> open)
    {
        open.Reverse();
        int i = 0;
        DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350.0) };
        void Next()
        {
            try
            {
                open[i]();
            }
            catch (Exception ex)
            {
                Trace("Win7 Start: usual: " + ex.Message);
            }
            if (++i >= open.Count)
            {
                t.Stop();
            }
        }
        t.Tick += delegate { Next(); };
        t.Start();
        Next();
    }

    // The rows under the pins after QaLook("habits"): at most six, nothing that is pinned, the usual ones first when it is
    // an hour the made-up user works in. Classic keeps its own list.
    internal (bool Ok, string Note) QaHabitRows()
    {
        List<W7Row> rows = _mainList.Children.OfType<W7Row>().Where(r => r.RowKind == W7Row.Kind.Program36).ToList();
        string note = string.Join(", ", rows.Select(r => r.Text));
        if (!Look.Premium)
        {
            return (!rows.Any(r => r.Tag as string == "w7:usual"), "classic: " + rows.Count + " rows");
        }
        bool usual = Habits.Usual(DateTime.Now).Count(k => !k.Contains("browser", StringComparison.Ordinal)) >= 2;
        bool ok = rows.Count is > 0 and <= 6 && rows.Any(r => r.Tag as string == "w7:usual") == usual && !rows.Any(r => r.Payload is AppEntry a && _qaPins.Contains(a.LaunchPath));
        return (ok, (usual ? "usual hour: " : "quiet hour: ") + note);
    }

    private void NotePick(string id)
    {
        if (!_qa && _view == View.Search)
        {
            Habits.Picked(_search.Text ?? string.Empty, id);
        }
    }

    // The result these letters meant before moves to the top, with its group; never above another one whose name is
    // exactly what was typed.
    internal static bool PutFirst(Dictionary<SearchGroup, List<SearchResult>> groups, List<SearchGroup> order, string id)
    {
        foreach ((SearchGroup g, List<SearchResult> list) in groups)
        {
            int at = list.FindIndex(r => !r.Weak && string.Equals(r.App?.LaunchPath ?? SearchUsageKey(r.Hit!), id, StringComparison.OrdinalIgnoreCase));
            if (at < 0)
            {
                continue;
            }
            SearchResult mine = list[at];
            if (mine.Match < SearchScore.Exact && groups.Values.Any(l => l.Any(r => r.Match >= SearchScore.Exact)))
            {
                return false;
            }
            list.RemoveAt(at);
            list.Insert(0, mine);
            order.Remove(g);
            order.Insert(0, g);
            return true;
        }
        return false;
    }
}
