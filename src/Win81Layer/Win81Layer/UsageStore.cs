using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Win81Layer;

public static class UsageStore
{
	public sealed class Record
	{
		public int Count { get; set; }

		public long FirstSeenTicks { get; set; }

		public long LastUsedTicks { get; set; }

		// starts per three hours of the day (0-3, 3-6 ... 21-24), local time
		public int[] Slots { get; set; }
	}

	public sealed class Data
	{
		public long BaselineTicks { get; set; }

		public Dictionary<string, Record> Apps { get; set; } = new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);
	}

	private static readonly string Path_ = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "usage.json");

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		WriteIndented = true
	};

	private static Data _data = new Data();

	private static readonly object _gate = new object();

	private static Dictionary<string, Record> _map => _data.Apps;

	public static void Load()
	{
		lock (_gate)
		{
			try
			{
				if (File.Exists(Path_))
				{
					_data = JsonSerializer.Deserialize<Data>(File.ReadAllText(Path_), JsonOptions) ?? new Data();
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Usage load failed: " + ex.Message);
			}
			if (_data.BaselineTicks == 0)
			{
				_data.BaselineTicks = DateTime.UtcNow.Ticks;
				Save();
			}
		}
	}

	private static void Save()
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;   // diagnostics and probes never write usage.json
		}
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(Path_));
			// atomic: write a tmp then move-overwrite (with a short retry for transient AV/indexer locks) so a
			// crash mid-write can't corrupt usage.json (mirrors SettingsStore)
			string tmp = Path_ + ".tmp";
			File.WriteAllText(tmp, JsonSerializer.Serialize(_data, JsonOptions));
			for (int i = 0; ; i++)
			{
				try
				{
					File.Move(tmp, Path_, overwrite: true);
					break;
				}
				catch when (i < 8)
				{
					System.Threading.Thread.Sleep(15);
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Usage save failed: " + ex.Message);
		}
	}

	public static bool IsNew(string path)
	{
		lock (_gate)
		{
			if (!_map.TryGetValue(path, out Record r) || r.Count > 0)
			{
				return false;
			}
			long grace = _data.BaselineTicks + TimeSpan.FromMinutes(2L).Ticks;
			long age = DateTime.UtcNow.Ticks - r.FirstSeenTicks;
			return r.FirstSeenTicks > grace && age < TimeSpan.FromDays(14).Ticks;
		}
	}

	public static void RegisterInventory(IEnumerable<AppEntry> apps, long nowTicks)
	{
		lock (_gate)
		{
			bool changed = false;
			foreach (AppEntry a in apps)
			{
				if (!_map.ContainsKey(a.LaunchPath))
				{
					_map[a.LaunchPath] = new Record
					{
						FirstSeenTicks = nowTicks
					};
					changed = true;
				}
			}
			if (changed)
			{
				Save();
			}
		}
	}

	public static void RecordLaunch(string path, long nowTicks)
	{
		lock (_gate)
		{
			if (!_map.TryGetValue(path, out Record r))
			{
				r = new Record
				{
					FirstSeenTicks = nowTicks
				};
				_map[path] = r;
			}
			r.Count++;
			if (r.Slots is not { Length: 8 })
			{
				r.Slots = new int[8];
			}
			r.Slots[SlotOf(nowTicks)]++;
			r.LastUsedTicks = nowTicks;
			Save();
		}
	}

	// A pinned button knows the program by its app id or its exe; the program list knows it by its app-folder name.
	public static void RecordPinLaunch(string launchPath, string aumid)
	{
		RecordLaunch(string.IsNullOrEmpty(aumid) ? launchPath : "shell:AppsFolder\\" + aumid, DateTime.UtcNow.Ticks);
	}

	internal static int SlotOf(long utcTicks)
	{
		return new DateTime(utcTicks, DateTimeKind.Utc).ToLocalTime().Hour / 3;
	}

	// 1 to 2: how much of a program's use falls in this part of the day. Programs with few starts stay near 1.
	public static double TimeOfDayBoost(string path, long nowTicks)
	{
		lock (_gate)
		{
			return _map.TryGetValue(path, out Record r) ? Boost(r.Slots, SlotOf(nowTicks)) : 1.0;
		}
	}

	internal static double Boost(int[] slots, int now)
	{
		if (slots is not { Length: 8 })
		{
			return 1.0;
		}
		int all = 0;
		foreach (int n in slots)
		{
			all += n;
		}
		// the neighbouring blocks count half, so 11:59 and 12:01 suggest nearly the same programs
		double near = slots[now] + 0.5 * (slots[(now + 7) % 8] + slots[(now + 1) % 8]);
		return 1.0 + Math.Min(1.0, near / (all + 3.0));
	}

	public static int Count(string path)
	{
		lock (_gate)
		{
			Record r;
			return _map.TryGetValue(path, out r) ? r.Count : 0;
		}
	}

	public static long FirstSeen(string path)
	{
		lock (_gate)
		{
			Record r;
			return _map.TryGetValue(path, out r) ? r.FirstSeenTicks : 0;
		}
	}

	public static long LastUsed(string path)
	{
		lock (_gate)
		{
			Record r;
			return _map.TryGetValue(path, out r) ? r.LastUsedTicks : 0;
		}
	}
}
