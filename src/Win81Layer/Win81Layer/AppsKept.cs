#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Win81Layer;

// What the launcher's small programs remember (sizes, what was open, choices): one small file of lines, name and value, written a
// moment after something changed. Names begin with the program's own: "notes.size".
internal static class AppsKept
{
	private static Dictionary<string, string>? _all;

	private static readonly HashSet<string> Mine = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // changed since the start

	private static Timer? _later;

	internal static bool Qa;   // the tests begin with nothing and write nothing

	internal static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer");

	private static string At => Path.Combine(Folder, "apps.txt");

	private static Dictionary<string, string> All
	{
		get
		{
			if (_all == null)
			{
				_all = Read();
				_unread = _all == null;
				_all ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			}
			return _all;
		}
	}

	private static bool _unread;   // the file is there and could not be read: it is not written over before it was

	private static Dictionary<string, string>? Read()
	{
		Dictionary<string, string> all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		for (int i = 0; !Qa; i++)
		{
			try
			{
				foreach (string line in File.Exists(At) ? File.ReadAllLines(At) : Array.Empty<string>())
				{
					int tab = line.IndexOf('\t');
					if (tab > 0)
					{
						all[line.Substring(0, tab)] = line.Substring(tab + 1);
					}
				}
				break;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				if (i == 3)
				{
					Logger.Log("Apps: what was kept: " + ex.Message);
					return null;
				}
				Thread.Sleep(15);   // (a scanner or a backup may hold it for a moment)
			}
		}
		return all;
	}

	// What could not be read before is read now, and what was changed meanwhile goes on top.
	private static bool Whole()
	{
		if (!_unread)
		{
			return true;
		}
		if (Read() is not { } disk)
		{
			return false;
		}
		foreach (string name in Mine)
		{
			if (_all!.TryGetValue(name, out string? now))
			{
				disk[name] = now;
			}
			else
			{
				disk.Remove(name);
			}
		}
		(_all, _unread) = (disk, false);
		return true;
	}

	internal static string? Get(string name)
	{
		lock (typeof(AppsKept))
		{
			return All.GetValueOrDefault(name);
		}
	}

	internal static void Set(string name, string? value)
	{
		lock (typeof(AppsKept))
		{
			value = value?.Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ');
			if (value == null ? !All.Remove(name) : All.TryGetValue(name, out string? old) && old == value)
			{
				return;
			}
			if (value != null)
			{
				All[name] = value;
			}
			if (_unread)
			{
				Mine.Add(name);
			}
			if (Qa || SettingsStore.ReadOnlyDiagnostics)
			{
				return;
			}
			_later ??= new Timer(delegate { Write(); });
			_later.Change(700, Timeout.Infinite);
		}
	}

	internal static void Write()
	{
		string text;
		lock (typeof(AppsKept))
		{
			_ = All;
			if (!Whole())
			{
				_later?.Change(5000, Timeout.Infinite);
				return;
			}
			text = string.Join("\r\n", All.Select(p => p.Key + "\t" + p.Value));
		}
		try
		{
			Directory.CreateDirectory(Folder);
			string part = At + ".part";
			File.WriteAllText(part, text, new UTF8Encoding(false));
			File.Move(part, At, overwrite: true);
		}
		catch (Exception ex)
		{
			Logger.Log("Apps: keeping: " + ex.Message);
		}
	}
}
