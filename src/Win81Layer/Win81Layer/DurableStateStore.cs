using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;

namespace Win81Layer;

internal sealed class DurableStateReadResult
{
	public string? Json { get; init; }

	public string Source { get; init; } = "missing";

	public bool PrimaryHealthy { get; init; }

	public bool Recovered { get; init; }
}

internal sealed class DurableStateCommitResult
{
	public bool PendingStored { get; init; }

	public bool PrimaryCommitted { get; init; }

	public bool RecoveryCommitted { get; init; }

	public bool IsDurable => PendingStored || PrimaryCommitted;
}

// One user-owned state root for every launcher build. A staged/source/live EXE must never carry its own
// mutable fallback copy, otherwise the layout selected after a transient read failure depends on which EXE ran.
internal static class DurableStateStore
{
	internal static bool ReadOnlyDiagnosticsSupported => true;
	private static readonly ConcurrentDictionary<string, object> Gates = new ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);

	public static readonly string RecoveryRoot = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"Win81Layer",
		"state");

	public static string PendingPath(string stateName) => StatePath(stateName, "pending");

	public static string LastGoodPath(string stateName) => StatePath(stateName, "lastgood");

	public static string PreviousPath(string stateName) => StatePath(stateName, "previous");

	public static DateTime GetStateStampUtc(string stateName, string primaryPath)
	{
		long ticks = 0;
		foreach (string path in new[] { primaryPath, PendingPath(stateName), LastGoodPath(stateName) })
		{
			try
			{
				if (File.Exists(path))
				{
					ticks = Math.Max(ticks, File.GetLastWriteTimeUtc(path).Ticks);
				}
			}
			catch
			{
			}
		}
		return ticks <= 0 ? DateTime.MinValue : new DateTime(ticks, DateTimeKind.Utc);
	}

	public static DurableStateReadResult Read(
		string stateName,
		string primaryPath,
		string? legacySeedPath,
		Func<string, bool> validate,
		int primaryAttempts = 8,
		bool repair = true)
	{
		repair &= !SettingsStore.ReadOnlyDiagnostics;
		object gate = Gates.GetOrAdd(stateName, static _ => new object());
		lock (gate)
		{
			if (!SettingsStore.ReadOnlyDiagnostics && Later.TryGetValue(stateName, out LaterWrite? mine))
			{
				WriteNewest(stateName, mine);
			}
			if (repair) Directory.CreateDirectory(RecoveryRoot);
			string pendingPath = PendingPath(stateName);
			if (TryReadValid(pendingPath, validate, 4, out string? pendingJson, out _))
			{
				bool promoted = repair && PromoteSnapshot(stateName, primaryPath, pendingJson!, validate, removePending: true);
				Logger.Log($"State[{stateName}] loaded pending user change; primary promotion={(promoted ? "ok" : "deferred")}");
				return new DurableStateReadResult
				{
					Json = pendingJson,
					Source = "pending",
					PrimaryHealthy = promoted,
					Recovered = true
				};
			}

			if (TryReadValid(primaryPath, validate, Math.Max(1, primaryAttempts), out string? primaryJson, out string? primaryError))
			{
				if (repair) RefreshLastGoodIfNeeded(stateName, primaryJson!);
				return new DurableStateReadResult
				{
					Json = primaryJson,
					Source = "primary",
					PrimaryHealthy = true
				};
			}

			string lastGoodPath = LastGoodPath(stateName);
			if (TryReadValid(lastGoodPath, validate, 4, out string? lastGoodJson, out _))
			{
				if (repair) ArchiveInvalidPrimary(stateName, primaryPath, primaryError);
				bool restored = repair && PromoteSnapshot(stateName, primaryPath, lastGoodJson!, validate, removePending: false);
				Logger.Log($"State[{stateName}] recovered from stable last-good; primary restore={(restored ? "ok" : "deferred")}");
				return new DurableStateReadResult
				{
					Json = lastGoodJson,
					Source = "lastgood",
					PrimaryHealthy = restored,
					Recovered = true
				};
			}

			if (!string.IsNullOrWhiteSpace(legacySeedPath)
				&& TryReadValid(legacySeedPath!, validate, 2, out string? legacyJson, out _))
			{
				DurableStateCommitResult migrated = repair ? CommitCore(stateName, primaryPath, legacyJson!, validate) : new DurableStateCommitResult();
				Logger.Log($"State[{stateName}] imported one-time legacy EXE seed; primary={(migrated.PrimaryCommitted ? "ok" : "queued")}");
				return new DurableStateReadResult
				{
					Json = legacyJson,
					Source = "legacy-seed",
					PrimaryHealthy = migrated.PrimaryCommitted,
					Recovered = true
				};
			}

			if (!string.IsNullOrWhiteSpace(primaryError))
			{
				Logger.Log($"State[{stateName}] unavailable and no recovery snapshot exists: {primaryError}");
			}
			return new DurableStateReadResult();
		}
	}

	public static DurableStateCommitResult Commit(string stateName, string primaryPath, string json, Func<string, bool> validate)
	{
		if (SettingsStore.ReadOnlyDiagnostics) throw new InvalidOperationException("State writes are disabled in read-only diagnostics mode.");
		object gate = Gates.GetOrAdd(stateName, static _ => new object());
		lock (gate)
		{
			if (Later.TryGetValue(stateName, out LaterWrite? w))
			{
				lock (w)
				{
					w.Json = null;   // older than this one
					w.StampTicks = 0;
				}
			}
			return CommitCore(stateName, primaryPath, json, validate);
		}
	}

	// ---- Writing in the background -----------------------------------------------------------------------------------
	// A verified commit writes four files through to the disk, about 27 ms: too long for the thread that draws. CommitSoon
	// takes the newest state and returns at once; a pool thread writes it through the same journal. States handed over
	// while one is being written replace each other, so only the newest follows. Read and Commit for the same state
	// always come after what was handed over here, and Flush (at process exit, and before another process is told to look)
	// writes what is left.
	private sealed class LaterWrite
	{
		internal string? Json;   // the newest state that is not in the file yet

		internal string PrimaryPath = "";

		internal Func<string, bool> Validate = static _ => true;

		internal Action<DurableStateCommitResult>? Written;

		internal long StampTicks;   // the files' stamp after our own last write

		internal int Failures;

		internal bool Running;
	}

	private const int MaxFailures = 5;

	private static readonly ConcurrentDictionary<string, LaterWrite> Later = new ConcurrentDictionary<string, LaterWrite>(StringComparer.OrdinalIgnoreCase);

	private static int _exitHooked;

	public static void CommitSoon(string stateName, string primaryPath, string json, Func<string, bool> validate, Action<DurableStateCommitResult>? written = null)
	{
		if (SettingsStore.ReadOnlyDiagnostics) throw new InvalidOperationException("State writes are disabled in read-only diagnostics mode.");
		if (Interlocked.Exchange(ref _exitHooked, 1) == 0)
		{
			AppDomain.CurrentDomain.ProcessExit += static (_, _) => Flush();
		}
		LaterWrite w = Later.GetOrAdd(stateName, static _ => new LaterWrite());
		lock (w)
		{
			w.Json = json;
			w.PrimaryPath = primaryPath;
			w.Validate = validate;
			w.Written = written;
			w.Failures = 0;
			if (w.Running)
			{
				return;
			}
			w.Running = true;
		}
		ThreadPool.UnsafeQueueUserWorkItem(static s => WriteUntilDone(s.stateName, s.w), (stateName, w), preferLocal: false);
	}

	// True while the newest state is the one this process handed to CommitSoon: still on its way to the file, or in it
	// and not changed by anyone since. The caller's own copy in memory is then the state.
	public static bool IsOurs(string stateName, string primaryPath)
	{
		if (!Later.TryGetValue(stateName, out LaterWrite? w))
		{
			return false;
		}
		long stamp;
		lock (w)
		{
			if (w.Json != null)
			{
				return true;
			}
			stamp = w.StampTicks;
		}
		return stamp != 0 && GetStateStampUtc(stateName, primaryPath).Ticks == stamp;
	}

	// Writes whatever is still on its way, on the calling thread.
	public static void Flush()
	{
		foreach (string stateName in Later.Keys)
		{
			object gate = Gates.GetOrAdd(stateName, static _ => new object());
			bool taken = false;
			try
			{
				Monitor.TryEnter(gate, 2000, ref taken);
				if (taken)
				{
					WriteNewest(stateName, Later[stateName]);
				}
			}
			catch (Exception ex)
			{
				Logger.Log($"State[{stateName}] flush failed: {ex.Message}");
			}
			finally
			{
				if (taken)
				{
					Monitor.Exit(gate);
				}
			}
		}
	}

	private static void WriteUntilDone(string stateName, LaterWrite w)
	{
		while (true)
		{
			bool ok = false;
			try
			{
				lock (Gates.GetOrAdd(stateName, static _ => new object()))
				{
					ok = WriteNewest(stateName, w);
				}
			}
			catch (Exception ex)
			{
				Logger.Log($"State[{stateName}] background write failed: {ex.Message}");
			}
			lock (w)
			{
				if (!ok && w.Json != null && ++w.Failures >= MaxFailures)
				{
					Logger.Log($"State[{stateName}] background write given up after {w.Failures} attempts; the file keeps its last state");
					w.Json = null;
					w.StampTicks = 0;
				}
				if (w.Json == null)
				{
					w.Running = false;
					return;
				}
			}
			if (!ok)
			{
				Thread.Sleep(400);
			}
		}
	}

	// Under the state's gate: the newest handed-over state goes to the files. True when there is nothing left to retry.
	private static bool WriteNewest(string stateName, LaterWrite w)
	{
		string? json;
		string path;
		Func<string, bool> validate;
		Action<DurableStateCommitResult>? written;
		lock (w)
		{
			(json, path, validate, written) = (w.Json, w.PrimaryPath, w.Validate, w.Written);
		}
		if (json == null)
		{
			return true;
		}
		DurableStateCommitResult result = CommitCore(stateName, path, json, validate);
		if (result.IsDurable)
		{
			long stamp = GetStateStampUtc(stateName, path).Ticks;
			lock (w)
			{
				w.StampTicks = stamp;
				w.Failures = 0;
				if (ReferenceEquals(w.Json, json))
				{
					w.Json = null;
				}
			}
		}
		written?.Invoke(result);
		return result.IsDurable;
	}

	private static DurableStateCommitResult CommitCore(string stateName, string primaryPath, string json, Func<string, bool> validate)
	{
		if (string.IsNullOrWhiteSpace(json) || !SafeValidate(validate, json))
		{
			Logger.Log($"State[{stateName}] commit rejected: serialized state did not validate");
			return new DurableStateCommitResult();
		}

		Directory.CreateDirectory(RecoveryRoot);
		string pendingPath = PendingPath(stateName);
		bool pendingStored = TryWriteAtomic(pendingPath, json, out string? pendingError);
		if (!pendingStored)
		{
			Logger.Log($"State[{stateName}] commit failed before primary write; pending journal unavailable: {pendingError}");
			return new DurableStateCommitResult();
		}

		BackupCurrentPrimary(stateName, primaryPath, validate, json);
		bool primaryCommitted = TryWriteAtomic(primaryPath, json, out string? primaryError)
			&& TryReadValid(primaryPath, validate, 2, out string? verified, out _)
			&& string.Equals(verified, json, StringComparison.Ordinal);
		if (!primaryCommitted)
		{
			Logger.Log($"State[{stateName}] primary commit deferred; user change is durable in {pendingPath}: {primaryError}");
			return new DurableStateCommitResult
			{
				PendingStored = true
			};
		}

		bool recoveryCommitted = TryWriteAtomic(LastGoodPath(stateName), json, out string? recoveryError);
		if (recoveryCommitted)
		{
			TryDelete(pendingPath);
		}
		else
		{
			Logger.Log($"State[{stateName}] primary committed but last-good refresh deferred; pending retained: {recoveryError}");
		}
		return new DurableStateCommitResult
		{
			PendingStored = true,
			PrimaryCommitted = true,
			RecoveryCommitted = recoveryCommitted
		};
	}

	private static bool PromoteSnapshot(string stateName, string primaryPath, string json, Func<string, bool> validate, bool removePending)
	{
		BackupCurrentPrimary(stateName, primaryPath, validate, json);
		if (!TryWriteAtomic(primaryPath, json, out _)
			|| !TryReadValid(primaryPath, validate, 2, out string? verified, out _)
			|| !string.Equals(verified, json, StringComparison.Ordinal))
		{
			return false;
		}
		if (!TryWriteAtomic(LastGoodPath(stateName), json, out _))
		{
			return false;
		}
		if (removePending)
		{
			TryDelete(PendingPath(stateName));
		}
		return true;
	}

	private static void BackupCurrentPrimary(string stateName, string primaryPath, Func<string, bool> validate, string replacement)
	{
		if (TryReadValid(primaryPath, validate, 1, out string? current, out _)
			&& !string.Equals(current, replacement, StringComparison.Ordinal))
		{
			TryWriteAtomic(PreviousPath(stateName), current!, out _);
		}
	}

	private static void RefreshLastGoodIfNeeded(string stateName, string json)
	{
		string path = LastGoodPath(stateName);
		if (TryReadText(path, 1, out string? existing, out _) && string.Equals(existing, json, StringComparison.Ordinal))
		{
			return;
		}
		TryWriteAtomic(path, json, out _);
	}

	private static void ArchiveInvalidPrimary(string stateName, string primaryPath, string? error)
	{
		if (string.IsNullOrWhiteSpace(error))
		{
			return;
		}
		try
		{
			if (!File.Exists(primaryPath))
			{
				return;
			}
			string archive = Path.Combine(RecoveryRoot, $"{SafeName(stateName)}.corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.json");
			using FileStream input = new FileStream(primaryPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			using FileStream output = new FileStream(archive, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
			input.CopyTo(output);
			output.Flush(flushToDisk: true);
			Logger.Log($"State[{stateName}] archived unreadable primary: {archive}");
		}
		catch
		{
		}
	}

	private static bool TryReadValid(string path, Func<string, bool> validate, int attempts, out string? json, out string? error)
	{
		json = null;
		if (!TryReadText(path, attempts, out string? text, out error))
		{
			return false;
		}
		if (!SafeValidate(validate, text!))
		{
			error = "content failed validation";
			return false;
		}
		json = text;
		return true;
	}

	private static bool TryReadText(string path, int attempts, out string? text, out string? error)
	{
		text = null;
		error = null;
		for (int attempt = 0; attempt < Math.Max(1, attempts); attempt++)
		{
			try
			{
				using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
				using StreamReader reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
				text = reader.ReadToEnd();
				return true;
			}
			catch (FileNotFoundException)
			{
				return false;
			}
			catch (DirectoryNotFoundException)
			{
				return false;
			}
			catch (Exception ex)
			{
				error = ex.Message;
				if (attempt + 1 < attempts)
				{
					Thread.Sleep(25);
				}
			}
		}
		return false;
	}

	private static bool TryWriteAtomic(string path, string content, out string? error)
	{
		error = null;
		string directory = Path.GetDirectoryName(path) ?? RecoveryRoot;
		string temp = path + ".tmp-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N");
		try
		{
			Directory.CreateDirectory(directory);
			using (FileStream stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
			using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
			{
				writer.Write(content);
				writer.Flush();
				stream.Flush(flushToDisk: true);
			}
			File.Move(temp, path, overwrite: true);
			return true;
		}
		catch (Exception ex)
		{
			error = ex.Message;
			return false;
		}
		finally
		{
			TryDelete(temp);
		}
	}

	private static bool SafeValidate(Func<string, bool> validate, string json)
	{
		try
		{
			return validate(json);
		}
		catch
		{
			return false;
		}
	}

	private static void TryDelete(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch
		{
		}
	}

	private static string StatePath(string stateName, string suffix)
	{
		return Path.Combine(RecoveryRoot, $"{SafeName(stateName)}.{suffix}.json");
	}

	private static string SafeName(string value)
	{
		foreach (char invalid in Path.GetInvalidFileNameChars())
		{
			value = value.Replace(invalid, '_');
		}
		return string.IsNullOrWhiteSpace(value) ? "state" : value;
	}
}
