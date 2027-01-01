#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Win81Layer;

// The helper that writes the lists of names (FileNames): this program with --file-names <folder> <letters>, no window. A
// drive that has a list gets only what changed since; one without a list, or whose journal does not reach back, is read whole.
internal static class FileNamesHelper
{
	internal const string Switch = "--file-names";

	internal static Action<string>? QaSaid;

	internal static int Run(string[] args)
	{
		int at = Array.IndexOf(args, Switch);
		if (args.Length < at + 3)
		{
			return 2;
		}
		string folder = args[at + 1];
		using Mutex one = new Mutex(false, "Win81Layer.FileNames");
		try
		{
			if (!one.WaitOne(0))
			{
				return 3;   // another one is at it
			}
		}
		catch (AbandonedMutexException) { }
		try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
		Stream answer = Console.OpenStandardOutput();
		int wrote = 0;
		foreach (char letter in args[at + 2])
		{
			Stopwatch t = Stopwatch.StartNew();
			string said;
			try { said = Make(folder, letter); }
			catch (Exception ex) { said = "error\t" + ex.GetType().Name + ": " + ex.Message; }
			wrote += said.StartsWith("error", StringComparison.Ordinal) ? 0 : 1;
			QaSaid?.Invoke($"{letter} {said.Replace('\t', ' ')} {t.ElapsedMilliseconds}");
			byte[] line = Encoding.UTF8.GetBytes($"{letter}\t{said}\t{t.ElapsedMilliseconds}\n");
			try { answer.Write(line); answer.Flush(); } catch (IOException) { }
			GC.Collect();
		}
		one.ReleaseMutex();
		return wrote > 0 ? 0 : 4;
	}

	// asked: the drive; as a small letter when sizes and dates are wanted too (SeekFacts, for Find files).
	private static string Make(string folder, char asked)
	{
		char letter = char.ToUpperInvariant(asked);
		using SafeFileHandle volume = Volume.Open(letter);
		if (volume.IsInvalid)
		{
			return "error\tno access";
		}
		if (!Volume.Journal(volume, out Volume.JournalFacts j))
		{
			return "error\tno journal";
		}
		NamesFile.Maker made = new NamesFile.Maker();
		string how = "read";
		if (NamesFile.Latest(folder, letter) is string last && NamesFile.Open(last) is NamesFile old)
		{
			using (old)
			{
				Dictionary<uint, FileNames.Change> changes = new Dictionary<uint, FileNames.Change>();
				Dictionary<uint, byte> linked = new Dictionary<uint, byte>();
				if (old.Head.Journal == j.Id && old.Head.Next >= j.First && Volume.Changes(volume, j.Id, old.Head.Next, changes, linked) is long next and >= 0)
				{
					Links(volume, old, changes, linked);
					Merge(old, changes, made);
					j.Next = next;
					how = "changed";
				}
			}
		}
		Stopwatch part = Stopwatch.StartNew();
		if (how == "read" && !Volume.ReadAll(volume, j.Next, made))
		{
			return "error\tnot readable";
		}
		QaSaid?.Invoke($"{letter} names read in {part.ElapsedMilliseconds}");
		if (made.Count == 0)
		{
			return "error\tempty";
		}
		made.Place();
		int count = made.Count;
		using (SeekFacts.Step facts = new SeekFacts.Step(folder, asked))
		{
			part.Restart();
			made.Write(folder, letter, j.Id, j.Next, Volume.Serial(letter) ?? 0u);
			QaSaid?.Invoke($"{letter} names written in {part.ElapsedMilliseconds}");
			made = null!;   // (as much memory as the names take: what follows needs some of its own)
			string more = facts.After(folder, letter, volume, j.Id, j.First);
			how += more.Length > 0 ? "\t" + count + "\t" + more : "\t" + count;
		}
		NamesFile.Clean(folder, letter);
		SeekFacts.Clean(folder, letter);
		return how;
	}

	// Files that got or lost one of several names: the one they are listed by stays while they have it, otherwise another one takes its place.
	private static unsafe void Links(SafeFileHandle volume, NamesFile old, Dictionary<uint, FileNames.Change> changes, Dictionary<uint, byte> linked)
	{
		if (linked.Count == 0)
		{
			return;
		}
		using SeekVolume.Asker ask = new SeekVolume.Asker(volume);
		foreach ((uint rec, byte kind) in linked)
		{
			(uint, string)? was = null;
			if (changes.TryGetValue(rec, out FileNames.Change? said))
			{
				if (said.Gone)
				{
					continue;
				}
				was = (said.Parent, said.Name);
			}
			else if (new ReadOnlySpan<uint>(old.Rec, old.Count).BinarySearch(rec) is int i and >= 0)
			{
				was = (old.Parent[i], Encoding.UTF8.GetString(old.Names + old.At[i], (int)(old.At[i + 1] - old.At[i]) - 1));
			}
			if (SeekVolume.Listed(ask.Names(rec), was) is (uint parent, string name) && was != (parent, name))
			{
				changes[rec] = new FileNames.Change(parent, name, said != null ? said.Is : new NamesFile.Trait { Late = ushort.MaxValue, Kind = kind }, false);
			}
		}
	}

	private static unsafe void Merge(NamesFile old, Dictionary<uint, FileNames.Change> changes, NamesFile.Maker into)
	{
		uint[] numbers = changes.Keys.Order().ToArray();
		int c = 0;
		void Fresh(uint rec)
		{
			if (changes[rec] is { Gone: false } x)
			{
				into.Add(rec, x.Parent, x.Name.AsSpan(), x.Is);
			}
		}
		for (int i = 0; i < old.Count; i++)
		{
			uint rec = old.Rec[i];
			while (c < numbers.Length && numbers[c] < rec)
			{
				Fresh(numbers[c++]);
			}
			if (c < numbers.Length && numbers[c] == rec)
			{
				Fresh(numbers[c++]);
				continue;
			}
			NamesFile.Trait t = old.Traits[i];
			t.Late -= (ushort)(t.Late / 24);   // (what was new is a little less so each time)
			into.Add(rec, old.Parent[i], new ReadOnlySpan<byte>(old.Names + old.At[i], (int)(old.At[i + 1] - old.At[i]) - 1), t);
		}
		while (c < numbers.Length)
		{
			Fresh(numbers[c++]);
		}
	}

	// ----- from the launcher

	private static int _busy;

	internal static bool Busy => Volatile.Read(ref _busy) != 0;

	internal static Func<string, char[], bool?>? QaRise;

	// The same with administrator rights, after the user's own click: Windows asks before. true: lists were written; null: the user said no.
	internal static async Task<bool?> Rise(string folder, char[] letters)
	{
		if (letters.Length == 0 || Interlocked.Exchange(ref _busy, 1) != 0)
		{
			return false;
		}
		try
		{
			if (QaRise != null)
			{
				return QaRise(folder, letters);
			}
			if (!ToolRun.CanRise || SettingsStore.ReadOnlyDiagnostics)
			{
				return false;
			}
			Directory.CreateDirectory(folder);   // (by the user, so that it stays the user's)
			ProcessStartInfo info = new ProcessStartInfo(ProgramFile.Here) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = AppContext.BaseDirectory };
			info.ArgumentList.Add(Switch);
			info.ArgumentList.Add(folder);
			info.ArgumentList.Add(new string(letters));
			using Process? p = Process.Start(info);
			if (p == null)
			{
				return false;
			}
			using CancellationTokenSource late = new CancellationTokenSource(TimeSpan.FromMinutes(10.0));
			await p.WaitForExitAsync(late.Token).ConfigureAwait(false);   // (one that takes longer goes on by itself: it ends when it is done)
			Logger.Log("[names] as administrator: " + p.ExitCode);
			return p.ExitCode == 0;
		}
		catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
		{
			return null;
		}
		catch (Exception ex)
		{
			Logger.Log("[names] as administrator: " + ex.Message);
			return false;
		}
		finally
		{
			Volatile.Write(ref _busy, 0);
		}
	}

	// Lets the helper write the lists of these drives. each: a drive is done (its letter, how many names; below 0: it could
	// not be read; why: for what reason, just before), on a thread of the pool.
	internal static async Task Ask(string folder, char[] letters, Action<char, long> each, Action<char, string>? why = null)
	{
		string? exe = Environment.ProcessPath;
		if (letters.Length == 0 || exe == null || !ProgramFile.Is(exe) || Interlocked.Exchange(ref _busy, 1) != 0)
		{
			return;
		}
		try
		{
			ProcessStartInfo info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = AppContext.BaseDirectory };
			info.ArgumentList.Add(Switch);
			info.ArgumentList.Add(folder);
			info.ArgumentList.Add(new string(letters));
			using Process p = Process.Start(info)!;
			using CancellationTokenSource late = new CancellationTokenSource(TimeSpan.FromMinutes(10.0));
			try
			{
				while (await p.StandardOutput.ReadLineAsync(late.Token).ConfigureAwait(false) is string line)
				{
					string[] said = line.Split('\t');
					Logger.Log("[names] " + line.Replace('\t', ' ') + " ms");
					if (said.Length > 2 && said[1] == "error")
					{
						why?.Invoke(said[0][0], said[2]);
					}
					each(said[0][0], said.Length > 2 && said[1] != "error" && long.TryParse(said[2], out long n) ? n : -1);
				}
			}
			catch (OperationCanceledException)
			{
				p.Kill();   // (this one process, by its handle)
			}
		}
		catch (Exception ex)
		{
			Logger.Log("[names] " + ex.Message);
		}
		finally
		{
			Volatile.Write(ref _busy, 0);
		}
	}
}
