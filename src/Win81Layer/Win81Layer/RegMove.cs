#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Win81Layer;

// How far a long piece of work is, for the window that waits for it, and the way to stop it.
internal sealed class RegGoing
{
	private readonly CancellationTokenSource _stop = new CancellationTokenSource();

	internal volatile string Word = "";   // what is being done at this moment; "": nothing that needs to be told

	internal volatile int Done, Of;       // keys

	internal readonly long Since = Environment.TickCount64;

	internal bool Agreed;                 // the question about a large key has been answered

	internal (int Keys, long Bytes)? Large;   // it is so large that there is a question first, and nothing was done

	internal bool Half;                   // a part was done, and could be neither finished nor taken back

	internal CancellationToken Token => _stop.Token;

	internal bool Stopped => _stop.IsCancellationRequested;

	internal bool Late { get; private set; }

	internal static Action<RegGoing>? QaTick;

	internal void At(string word, int of) => (Done, Of, Word) = (0, of, word);

	internal void Tick()
	{
		Done++;
		QaTick?.Invoke(this);
	}

	// False: too late, something has been taken away already.
	internal bool Cancel()
	{
		lock (_stop)
		{
			if (!Late)
			{
				_stop.Cancel();
			}
			return !Late;
		}
	}

	// Asked before anything is taken away. False: it was cancelled.
	internal bool GoOn()
	{
		lock (_stop)
		{
			return Late = !Stopped;
		}
	}
}

// A key that gets another name. Windows has one call for that, and it can stop the whole PC (26200: its kernel writes past a page of the
// key's memory), so it is never used. A copy with the new name is made beside the key, read again and compared, and only then the old
// key goes. Everything that is in it is in the journal before the first step, so it can be finished or put back from there, wherever it
// was cut off.
internal sealed class RegMove
{
	internal enum End { Done, NotDone, Cut }   // NotDone: everything is as before. Cut: both keys are there, and the journal knows of it

	internal const int Longest = 255;

	internal const string Cancelled = "You cancelled it.";

	internal static (int Keys, long Bytes) Much = (2000, 5L * 1024L * 1024L), Most = (200_000, 512L * 1024L * 1024L);   // from here on it is asked about; more is not done

	internal readonly string From, To, Between;   // Between: a name for the time in the middle, when only the size of letters changes

	private RegBranch? _all;

	internal string? File;   // where the branch lies when it is large

	internal RegBranch All => _all ??= RegPack.Load(File ?? throw new IOException("the branch is not there"));

	// False: the file is damaged or gone.
	internal bool Known
	{
		get
		{
			try
			{
				return All != null;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				return false;
			}
		}
	}

	internal RegMove(string from, string to, string between, RegBranch? all, string? file = null) => (From, To, Between, _all, File) = (from, to, between, all, file);

	// The same the other way round.
	internal RegMove Turned() => new RegMove(To, From, Between, All, File);

	// Why this cannot be the name of a key, null: it can.
	internal static string? Named(string name) => name.Length == 0 || name.Contains('\\') ? "The name of a key cannot be empty and cannot have a \\ in it."
		: name.Contains('\0') ? "Windows does not take this name." : name.Length > Longest ? "The name of a key can have " + Longest + " letters at most." : null;

	internal static string There(string path) => "There is a key \"" + RegKeys.NameOf(path) + "\" already.";

	// Reads the key and says what stands against another name for it, before anything is changed. null: nothing does.
	internal static string? Look(string path, string name, RegGoing? going, out RegMove? move)
	{
		string to = RegKeys.ParentOf(path) + "\\" + name, where = RegKeys.Short(path);
		bool letters = to.Equals(path, StringComparison.OrdinalIgnoreCase);
		move = null;
		if (Named(name) is string bad)
		{
			return bad;
		}
		if (!letters && RegKeys.Exists(to))
		{
			return There(to);
		}
		going?.At("Reading", 0);
		List<string> unread = new List<string>(), hidden = new List<string>();
		RegBranch? all = RegKeys.Branch(path, unread, out int e, going?.Token ?? default, link: true, hidden, going);
		if (going is { Stopped: true })
		{
			return Cancelled;
		}
		if (all == null)
		{
			return where + ": " + RegKeys.Why(e) + ".";
		}
		if (Unfit(path, unread, hidden, all) is string unfit)
		{
			return unfit;
		}
		(int keys, _, long bytes) = all.Size();
		if (keys + 1 > Most.Keys || bytes > Most.Bytes)
		{
			return where + " holds " + RegText.Many(keys, "key", "keys") + " with " + RegText.Size(bytes) + ". That is too much to be copied, and a new name is given by making a copy.";
		}
		if (RegKeys.Held(path, all, going?.Token ?? default) is string held)
		{
			return RegKeys.Short(held) + ": " + RegKeys.Why(RegKeys.Denied) + ".";
		}
		if (going is { Agreed: false } && (keys + 1 > Much.Keys || bytes > Much.Bytes))
		{
			going.Large = (keys, bytes);
			return where + " is large.";
		}
		string between = letters ? RegKeys.ParentOf(path) + "\\" + name.Substring(0, Math.Min(name.Length, Longest - 9)) + " " + Guid.NewGuid().ToString("N").Substring(0, 8) : "";
		// (the name as it is stored: whoever asks for it may have written it with other letters)
		move = new RegMove(RegKeys.ParentOf(path) + "\\" + (RegKeys.Spelled(path) ?? RegKeys.NameOf(path)), to, between, all);
		return null;
	}

	// What keeps a key from being brought back as it was, null: nothing.
	internal static string? Unfit(string path, List<string> unread, List<string>? hidden, RegBranch? all)
	{
		string where = RegKeys.Short(path);
		string Few(List<string> keys) => RegKeys.Short(keys[0]) + (keys.Count > 1 ? " and others" : "") + ".";
		return unread.Count > 0 ? RegText.Many(unread.Count, "key", "keys") + " below " + where + " cannot be read with your rights, so they could not be put back: " + Few(unread)
			: all != null && RegKeys.HoldsLink(all) ? "Below " + where + " is a link to another key. Links are not changed here."
			: hidden is { Count: > 0 } ? "Windows does not tell who may do what with " + RegText.Many(hidden.Count, "key", "keys") + " of " + where + ", so they could not be put back: " + Few(hidden) : null;
	}

	// Does it. stage is told after every step that has been looked at, so that it can be written down.
	internal (End End, string Why) Make(Action<int>? stage = null, RegGoing? going = null)
	{
		if (Between.Length == 0)
		{
			return Over(From, To, 0, stage, going);
		}
		// (Windows takes large and small letters for the same, so a copy with the new name cannot stand beside it)
		(End end, string why) = Over(From, Between, 0, stage, going);
		if (end != End.Done)
		{
			return (end, why);
		}
		(end, why) = Over(Between, To, 2, stage, going);
		return end == End.NotDone && Over(Between, From, 2, null, null).End != End.Done ? (End.Cut, why) : (end, why);
	}

	private (End End, string Why) Over(string from, string to, int before, Action<int>? stage, RegGoing? going)
	{
		int keys = All.Size().Keys + 1;
		going?.At("Copying", keys);
		int e = RegKeys.Become(to, All, RegKeys.Fill.New, going, out bool made);
		if (!made)
		{
			return (End.NotDone, e == RegKeys.Cancelled ? Cancelled : e == RegKeys.Already ? There(to) : RegKeys.Short(to) + ": " + RegKeys.Why(e) + ".");
		}
		string? wrong = e == RegKeys.Cancelled ? Cancelled : e != 0 ? RegKeys.Short(to) + ": " + RegKeys.Why(e) + "." : null;
		if (wrong == null)
		{
			going?.At("Comparing", keys * 2);
			wrong = !Stands(to, All, going) ? going is { Stopped: true } ? Cancelled : "The copy under the new name did not become the same."
				: !Stands(from, All, going) ? going is { Stopped: true } ? Cancelled : Changed(from) : null;
		}
		if (wrong == null && going?.GoOn() == false)
		{
			wrong = Cancelled;
		}
		if (wrong == null)
		{
			try
			{
				stage?.Invoke(before + 1);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				wrong = "It could not be written down for undoing (" + ex.Message.TrimEnd('.') + ").";
			}
		}
		if (wrong != null)
		{
			return (Away(to) ? End.NotDone : End.Cut, wrong);
		}
		going?.At("Taking the old key away", keys);
		e = RegKeys.Delete(from, going);
		if (e != 0)
		{
			// half way: the old key is made whole again, and only then the copy goes. What somebody has written there meanwhile stays
			// (and may be what kept Windows from taking the key away)
			bool whole = RegKeys.Become(from, All, RegKeys.Fill.Missing) == 0;
			RegBranch? now = Now(from, out _);
			wrong = Foreign(now, All) ? Changed(from) : RegKeys.Short(from) + ": " + RegKeys.Why(e) + ".";
			return (whole && Holds(now, All) && Away(to) ? End.NotDone : End.Cut, wrong);
		}
		try
		{
			stage?.Invoke(before + 2);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Logger.Log("Reg: a new name was not written down to its end: " + ex.Message);   // (it is done all the same, and the next start sees that)
		}
		return (End.Done, "");
	}

	private static string Changed(string path) => "Another program has changed " + RegKeys.Short(path) + " meanwhile. Try it again.";

	private static bool Away(string path) => RegKeys.Delete(path) == 0 && !RegKeys.Exists(path);

	private static RegBranch? Now(string path, out string? wrong, RegGoing? going = null)
	{
		List<string> unread = new List<string>(), hidden = new List<string>();
		RegBranch? now = RegKeys.Branch(path, unread, out int e, going?.Token ?? default, link: true, hidden, going);
		wrong = e is not 0 and not RegKeys.Gone ? RegKeys.Short(path) + ": " + RegKeys.Why(e) + "." : Unfit(path, unread, hidden, now);
		return wrong == null ? now : null;
	}

	private static bool Stands(string path, RegBranch all, RegGoing? going = null) => Now(path, out _, going) is RegBranch now && RegBranch.Same(now, all, all: true);

	// ----- when it was cut off

	// Everything of the branch is there, whatever else is, and whatever its values are by now.
	private static bool Holds(RegBranch? now, RegBranch all)
	{
		if (now == null)
		{
			return false;
		}
		HashSet<string> values = now.Values.Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		Dictionary<string, RegBranch> subs = Subs(now);
		return all.Values.TrueForAll(v => values.Contains(v.Name)) && all.Subs.TrueForAll(s => Holds(subs.GetValueOrDefault(s.Name), s));
	}

	// Something is there that the branch does not have: it was written since, by somebody else.
	private static bool Foreign(RegBranch? now, RegBranch all)
	{
		if (now == null)
		{
			return false;
		}
		Dictionary<string, RegVal> values = new Dictionary<string, RegVal>(StringComparer.OrdinalIgnoreCase);
		all.Values.ForEach(v => values[v.Name] = v);
		Dictionary<string, RegBranch> subs = Subs(all);
		return now.Values.Exists(v => !v.Same(values.GetValueOrDefault(v.Name))) || now.Subs.Exists(s => !subs.TryGetValue(s.Name, out RegBranch? w) || Foreign(s, w));
	}

	private static Dictionary<string, RegBranch> Subs(RegBranch b)
	{
		Dictionary<string, RegBranch> all = new Dictionary<string, RegBranch>(StringComparer.OrdinalIgnoreCase);
		b.Subs.ForEach(s => all[s.Name] = s);
		return all;
	}

	// The branch without the keys that were only there until Windows ended, and have gone with it from everywhere.
	private static RegBranch Lasting(RegBranch all, params RegBranch?[] now)
	{
		RegBranch b = new RegBranch(all.Name) { Guard = all.Guard, Class = all.Class, Volatile = all.Volatile };
		b.Values.AddRange(all.Values);
		Dictionary<string, RegBranch>[] there = now.Where(n => n != null).Select(n => Subs(n!)).ToArray();
		foreach (RegBranch s in all.Subs)
		{
			RegBranch?[] same = there.Select(t => t.GetValueOrDefault(s.Name)).ToArray();
			if (!s.Volatile || same.Any(x => x != null))
			{
				b.Subs.Add(Lasting(s, same));
			}
		}
		return b;
	}

	// -1: as it was before, 1: as it should become, 0: somewhere between, and that is a question. looked: whether a copy had been made and
	// looked at, so that the old key may have lost something. ended: when the journal says that it was over. Windows writes the registry
	// to the disk a little later than the journal, so when the power goes the keys can be behind what the journal says: a key that was not
	// touched since then is a rest of it. One that was is somebody's own, made again under the old name.
	internal int Where(bool looked, DateTime ended)
	{
		bool over = ended != default;
		bool Rest(string path) => RegKeys.Exists(path) && (!over || RegKeys.Info(path).Written.ToUniversalTime() <= ended);
		if (Between.Length > 0)
		{
			return Rest(Between) ? 0 : RegKeys.Spelled(From) is not string name ? over || All.Volatile ? 1 : 0 : name == RegKeys.NameOf(To) || !Rest(From) ? 1 : looked && !over && !Whole(From) ? 0 : -1;
		}
		bool from = Rest(From), to = RegKeys.Exists(To);
		return from && to ? 0 : to ? 1 : from ? looked && !over && !Whole(From) ? 0 : -1 : over || All.Volatile ? 1 : 0;
	}

	private bool Whole(string path) => Now(path, out _) is RegBranch now && Holds(now, Lasting(All, now));

	// Whether somebody has written into one of the keys since, so that taking it away would lose something. wrong: they cannot be read.
	internal bool Touched(out string? wrong)
	{
		bool foreign = false;
		wrong = null;
		foreach (string path in new[] { From, To, Between }.Where(p => p.Length > 0))
		{
			RegBranch? now = Now(path, out string? no);
			wrong ??= no;
			foreign |= Foreign(now, All);
		}
		return foreign;
	}

	// The two keys as the journal knows them: what one change of its own makes of them when somebody has written into them since.
	internal IEnumerable<RegStep> Steps(bool back)
	{
		string good = back ? From : To;
		yield return RegStep.Key(good, All);
		yield return RegStep.Key(Between.Length > 0 ? Between : back ? To : From, null);
	}

	// Brings what was cut off to its end, or back to its beginning, whatever is there of the keys. The one that stays is made whole and
	// looked at before the other goes. Returns what went wrong; then nothing is lost, and it can be tried again.
	internal string? Settle(bool back, RegGoing? going = null)
	{
		string good = back ? From : To, bad = back ? To : From;
		int keys = All.Size().Keys + 1;
		going?.At("Putting it in order", 0);
		RegBranch all = Lasting(All, new[] { From, To, Between }.Where(p => p.Length > 0).Select(p => Now(p, out _)).ToArray());
		string? Whole(string path)
		{
			if (Stands(path, all))
			{
				return null;
			}
			// (a copy that was cut off is made anew: its keys may not have had their rights yet, and the keys below got them from there.
			// Of the old key only what has gone is put back)
			if (path != From && Gone(path) is string no)
			{
				return no;
			}
			going?.At("Copying", keys);
			int e = RegKeys.Become(path, all, RegKeys.Fill.All, going);
			return e != 0 ? RegKeys.Short(path) + ": " + RegKeys.Why(e) + "." : RegBranch.Same(Now(path, out _), all) ? null : RegKeys.Short(path) + " did not become what it was.";
		}
		string? Gone(string path)
		{
			int e = RegKeys.Delete(path);
			return e != 0 ? RegKeys.Short(path) + ": " + RegKeys.Why(e) + "." : null;
		}
		going?.GoOn();   // (from here on it is not stopped any more)
		if (Between.Length == 0)
		{
			return Whole(good) ?? Gone(bad);
		}
		// (one key under both names: when it has the wrong one, or is not there, all of it has to lie under the name in the middle first)
		string? name = RegKeys.Spelled(good), wrong = null;
		if (name != null && name != RegKeys.NameOf(good))
		{
			wrong = Whole(Between) ?? Gone(good);
		}
		return wrong ?? Whole(good) ?? Gone(Between);
	}
}
