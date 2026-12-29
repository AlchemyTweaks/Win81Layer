#nullable enable

using System;
using System.Collections.Generic;

namespace Win81Layer;

// When each program was last in front, since the launcher started, so that the Activity window can say what only sits there
// taking memory. Kept in memory only, never written down.
internal static class LastUsed
{
	private static readonly Dictionary<string, long> Left = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

	private static readonly long Since = Environment.TickCount64;

	private static string _front = "";

	// Another window is in front (the bars' thread, once per change).
	internal static void Front(nint window) => Note(Slipstream.ProgramOf(window), Environment.TickCount64);

	internal static void Note(string path, long now)
	{
		lock (Left)
		{
			if (_front.Length > 0)
			{
				Left[_front] = now;
			}
			_front = path;
			if (path.Length > 0)
			{
				Left[path] = now;
			}
		}
	}

	// It was heard, so somebody listens to it.
	internal static void Heard(string path, long now)
	{
		lock (Left)
		{
			Left[path] = now;
		}
	}

	internal static bool Known(string path)
	{
		lock (Left)
		{
			return Left.ContainsKey(path);
		}
	}

	// For how long (ms) nobody has used it; no more than it has run for, or than the launcher has watched.
	internal static long NotFor(string path, long started, long now, long nowFile)
	{
		long most = Math.Min(now - Since, Math.Max(0L, (nowFile - started) / 10000L));
		lock (Left)
		{
			if (string.Equals(path, _front, StringComparison.OrdinalIgnoreCase))
			{
				return 0L;
			}
			return Left.TryGetValue(path, out long at) ? Math.Min(most, now - at) : most;
		}
	}

	internal static void QaClear()
	{
		lock (Left)
		{
			Left.Clear();
			_front = "";
		}
	}
}
