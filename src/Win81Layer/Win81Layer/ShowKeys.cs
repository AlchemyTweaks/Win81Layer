#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Win81Layer;

internal enum ShowAct
{
	Zoom = 1,
	Draw,
	Timer,
	Live,
	Board
}

// A key with what is held down beside it. Written and read as people write it: "Ctrl+Alt+1".
internal readonly record struct ShowChord(uint Mods, uint Key)
{
	internal const uint Alt = 1, Ctrl = 2, Shift = 4;

	internal bool Is => Key != 0;

	private static readonly (string Name, uint Key)[] Named =
	{
		("Space", 0x20), ("Page Up", 0x21), ("Page Down", 0x22), ("End", 0x23), ("Home", 0x24), ("Left", 0x25), ("Up", 0x26), ("Right", 0x27), ("Down", 0x28), ("Insert", 0x2D), ("Delete", 0x2E),
		("Tab", 0x09), ("Backspace", 0x08), ("Enter", 0x0D), ("Esc", 0x1B), ("Pause", 0x13), ("Scroll Lock", 0x91), ("Print Screen", 0x2C), ("Minus", 0xBD), ("Equals", 0xBB), ("Comma", 0xBC), ("Period", 0xBE), ("Backtick", 0xC0), ("Slash", 0xBF),
		("Semicolon", 0xBA), ("Quote", 0xDE), ("Left bracket", 0xDB), ("Right bracket", 0xDD), ("Backslash", 0xDC), ("Num *", 0x6A), ("Num Plus", 0x6B), ("Num -", 0x6D), ("Num .", 0x6E), ("Num /", 0x6F)
	};

	private static string NameOf(uint key) => key switch
	{
		>= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)key).ToString(),
		>= 0x70 and <= 0x87 => "F" + (key - 0x6F).ToString(CultureInfo.InvariantCulture),
		>= 0x60 and <= 0x69 => "Num " + (key - 0x60).ToString(CultureInfo.InvariantCulture),
		_ => Named.FirstOrDefault(n => n.Key == key).Name ?? ""
	};

	public override string ToString()
	{
		string name = NameOf(Key);
		return name.Length == 0 ? "" : ((Mods & Ctrl) != 0 ? "Ctrl+" : "") + ((Mods & Alt) != 0 ? "Alt+" : "") + ((Mods & Shift) != 0 ? "Shift+" : "") + name;
	}

	internal static ShowChord Parse(string? text)
	{
		uint mods = 0;
		string rest = text?.Trim() ?? "";
		for (bool more = true; more;)
		{
			more = false;
			foreach ((string word, uint bit) in new[] { ("Ctrl+", Ctrl), ("Alt+", Alt), ("Shift+", Shift) })
			{
				if (rest.StartsWith(word, StringComparison.OrdinalIgnoreCase))
				{
					(mods, rest, more) = (mods | bit, rest.Substring(word.Length).TrimStart(), true);
				}
			}
		}
		for (uint key = 1; key < 0xFF; key++)
		{
			if (NameOf(key) is { Length: > 0 } name && name.Equals(rest, StringComparison.OrdinalIgnoreCase))
			{
				return new ShowChord(mods, key);
			}
		}
		return default;
	}

	// Why it cannot be one of ours; null: it can. What everybody writes with or Windows itself lives on stays free.
	internal string? Refused()
	{
		if (NameOf(Key).Length == 0)
		{
			return "This key cannot be used";
		}
		bool far = Key is >= 0x7C and <= 0x87;   // F13 to F24, which no keyboard sends by accident
		if ((Mods & (Ctrl | Alt)) == 0 && !far)
		{
			return "Hold Ctrl or Alt with it";
		}
		if (Key == 0x1B || Key == 0x09 && (Mods & Alt) != 0 || Mods == Alt && Key is 0x73 or 0x20 or 0x0D || Key == 0x2E && (Mods & (Ctrl | Alt)) == (Ctrl | Alt) || Key == 0x08 && Mods == (Ctrl | Alt | Shift) || Key == 0x52 && Mods == (Ctrl | Alt | Shift))
		{
			return "Windows or the launcher needs this one";
		}
		if (Mods == Ctrl && (Key is >= 0x41 and <= 0x5A or >= 0x20 and <= 0x2E or 0x08 or 0x0D or 0x09))
		{
			return "Every program uses this one. Add Alt or Shift";
		}
		if (Mods == Alt && Key is >= 0x41 and <= 0x5A)
		{
			return "Programs open their menus with it. Add Ctrl";
		}
		return null;
	}
}

// Who asks Windows for a key. The tests have their own, so that nothing is ever taken from the user's keyboard by one.
internal interface IShowKeys
{
	bool Take(int id, uint mods, uint key);

	void Free(int id);

	void Close();
}

// The tools for presentations: whether they are switched on, their keys, and what starts them. Nothing of this exists before they
// are switched on, and nothing but the entry of a key in Windows' own list while none is used: no window on a screen, no hook, no clock.
internal static class ShowTools
{
	internal const string Name = "For presentations";

	internal const int Glyph = 0xE786;

	internal static readonly (ShowAct Act, string Id, string Name, string Says, string Key, int Glyph)[] All =
	{
		(ShowAct.Zoom, "zoom", "Zoom", "A still picture of the screen, larger around the mouse", "Ctrl+Alt+1", 0xE8A3),
		(ShowAct.Draw, "draw", "Draw on the screen", "Pen, lines, arrows, shapes, marker, text and blur", "Ctrl+Alt+2", 0xE70F),
		(ShowAct.Timer, "timer", "Break timer", "A calm countdown that fills the screen", "Ctrl+Alt+3", 0xE916),
		(ShowAct.Live, "live", "Live zoom", "Larger around the mouse while the screen goes on working", "Ctrl+Alt+4", 0xE7B3),
		(ShowAct.Board, "board", "Board", "An empty white or black page to draw on", "Ctrl+Alt+5", 0xE7C3)
	};

	internal static (ShowAct Act, string Id, string Name, string Says, string Key, int Glyph) Of(ShowAct act) => All[(int)act - 1];

	internal static bool On => AppsKept.Get("show.on") == "1";

	internal static ShowChord KeyOf(ShowAct act) => AppsKept.Get("show.key." + Of(act).Id) is string own ? ShowChord.Parse(own) : ShowChord.Parse(Of(act).Key);

	// Words for why it was not taken; null: it is kept (and asked for, when the tools are on).
	internal static string? SetKey(ShowAct act, ShowChord key)
	{
		if (key.Is)
		{
			if (key.Refused() is string why)
			{
				return why;
			}
			foreach (var other in All)
			{
				if (other.Act != act && KeyOf(other.Act) == key)
				{
					return "\"" + other.Name + "\" has this key";
				}
			}
			if (key.Mods == KeyOf(ShowAct.Live).Mods && key.Key is 0x26 or 0x28 && act != ShowAct.Live)
			{
				return "Live zoom uses it for its size";
			}
		}
		AppsKept.Set("show.key." + Of(act).Id, key.Is ? key.ToString() : "none");
		Follow();
		return null;
	}

	internal static void Switch(bool on)
	{
		AppsKept.Set("show.on", on ? "1" : null);
		if (!on)
		{
			ShowLive.End(atOnce: false);   // (its key goes, so it may not stay)
		}
		Follow();
	}

	// ----- the keys

	internal static IShowKeys? QaKeys;

	private static IShowKeys? _keys;

	private static readonly Dictionary<ShowAct, ShowChord> Held = new Dictionary<ShowAct, ShowChord>();

	private static readonly HashSet<ShowAct> Taken = new HashSet<ShowAct>();   // by another program

	// Another program has it: asked for and not given.
	internal static bool IsTaken(ShowAct act) => Taken.Contains(act);

	internal static bool IsHeld(ShowAct act) => Held.ContainsKey(act);

	private static bool Mine => QaKeys != null || !SettingsStore.ReadOnlyDiagnostics && Application.Current is App { IsRunningShell: true };

	private static bool _followed;

	// Upkeep of the shell, a moment after the start: by then the programs that start with Windows have asked for theirs.
	internal static void Tick(bool safeMode)
	{
		if (!_followed && !safeMode)
		{
			_followed = true;
			Follow();
		}
	}

	// The keys as they are wished now. UI thread.
	internal static void Follow()
	{
		if (!Mine)
		{
			return;
		}
		_followed = true;
		if (!On)
		{
			_keys?.Close();   // (with their window all keys are free again)
			_keys = null;
			Held.Clear();
			Taken.Clear();
			return;
		}
		foreach (var tool in All)
		{
			ShowChord wanted = KeyOf(tool.Act);
			if (Held.TryGetValue(tool.Act, out ShowChord now))
			{
				if (now == wanted)
				{
					continue;
				}
				_keys?.Free((int)tool.Act);
				Held.Remove(tool.Act);
			}
		}
		Taken.Clear();
		foreach (var tool in All)
		{
			ShowChord wanted = KeyOf(tool.Act);
			if (!wanted.Is || Held.ContainsKey(tool.Act))
			{
				continue;
			}
			_keys ??= QaKeys ?? new WindowsKeys();
			if (_keys.Take((int)tool.Act, wanted.Mods, wanted.Key))
			{
				Held[tool.Act] = wanted;
			}
			else
			{
				Taken.Add(tool.Act);
				Logger.Log($"For presentations: {wanted} belongs to another program, so it does not start \"{tool.Name}\"");
			}
		}
	}

	// While somebody chooses another key, the ones there are must not start anything. Follow() brings them back.
	internal static void Rest()
	{
		_keys?.Close();
		_keys = null;
		Held.Clear();
		Taken.Clear();
	}

	// Two more keys, only while live zoom is on: its size.
	internal static bool TakeMore(int id, uint mods, uint key)
	{
		_keys ??= QaKeys ?? (Mine ? new WindowsKeys() : null);
		return _keys?.Take(id, mods, key) == true;
	}

	internal static void FreeMore(int id)
	{
		_keys?.Free(id);
		if (!On && Held.Count == 0)
		{
			_keys?.Close();
			_keys = null;
		}
	}

	internal static void Heard(int id)
	{
		if (id >= 1 && id <= All.Length)
		{
			Do((ShowAct)id);
		}
		else
		{
			ShowLive.Heard(id);
		}
	}

	private sealed class WindowsKeys : IShowKeys
	{
		private readonly HwndSource _ear = new HwndSource(new HwndSourceParameters("AlchemyLauncher.ShowKeys") { ParentWindow = new nint(-3), WindowStyle = 0 });   // HWND_MESSAGE

		internal WindowsKeys() => _ear.AddHook(delegate(nint h, int message, nint w, nint l, ref bool handled)
		{
			if (message == 0x312)   // WM_HOTKEY
			{
				handled = true;
				Heard((int)w);
			}
			return 0;
		});

		// (16: a key that is held down is heard once. The size of live zoom may repeat.)
		public bool Take(int id, uint mods, uint key) => RegisterHotKey(_ear.Handle, id, (id <= 5 ? 0x4000u : 0u) | mods, key);

		public void Free(int id) => UnregisterHotKey(_ear.Handle, id);

		public void Close() => _ear.Dispose();

		[DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

		[DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
	}

	// ----- a key of ours that also types something: Ctrl and Alt together are AltGr on many keyboards

	internal static Func<uint, string?>? QaTypes;

	private const string Signs = "@#{}[]|\\~\u20AC\u00A3\u00B2\u00B3\u00A7\u00B6\u00A4\u00A6\u00B5\u00AB\u00BB\u00B0\u00B1\u00BD\u00BC\u00BE\u00B9\u00A1\u00BF\u00DF\u00D7\u00F7\u00AC\u00A2\u00A5\u0385\u0384\u2018\u2019\u00AE\u00A9\u0142\u0141\u0111\u0110\u00F3\u00E1\u00E9\u00ED\u00FA";

	// "@ in German", or null. Asked only by the settings page.
	internal static string? AlsoTypes(ShowChord key)
	{
		if ((key.Mods & (ShowChord.Ctrl | ShowChord.Alt)) != (ShowChord.Ctrl | ShowChord.Alt))
		{
			return null;
		}
		if (QaTypes != null)
		{
			return QaTypes(key.Key);
		}
		int wanted = (int)key.Key | 0x600 | ((key.Mods & ShowChord.Shift) != 0 ? 0x100 : 0);
		nint[] all = new nint[32];
		int n = GetKeyboardLayoutList(all.Length, all);
		for (int i = 0; i < n; i++)
		{
			foreach (char c in Signs)
			{
				if (VkKeyScanExW(c, all[i]) == wanted)
				{
					string language;
					try
					{
						CultureInfo culture = CultureInfo.GetCultureInfo((int)(all[i] & 0xFFFF));
						language = (culture.IsNeutralCulture ? culture : culture.Parent).EnglishName;
					}
					catch (CultureNotFoundException)
					{
						language = "one of your languages";
					}
					return c + " in " + language;
				}
			}
		}
		return null;
	}

	[DllImport("user32.dll")] private static extern short VkKeyScanExW(char c, nint layout);

	[DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int most, [Out] nint[] list);

	// ----- what starts them

	internal static Action<ShowAct>? QaDo;

	// From a key at once. From a menu, a card or the settings a moment later: what was clicked is to be gone from the picture.
	internal static void Do(ShowAct act, bool clicked = false)
	{
		if (QaDo != null)
		{
			QaDo(act);
			return;
		}
		if (clicked && act is not (ShowAct.Timer or ShowAct.Board))
		{
			DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(act == ShowAct.Live ? 60.0 : 220.0) };
			t.Tick += delegate
			{
				t.Stop();
				Start(act);
			};
			t.Start();
			return;
		}
		Start(act);
	}

	private static void Start(ShowAct act)
	{
		try
		{
			switch (act)
			{
			case ShowAct.Timer:
				ShowBreak.Toggle();
				break;
			case ShowAct.Live:
				ShowLive.Toggle();
				break;
			default:
				ShowWindow.Begin(act);
				break;
			}
		}
		catch (Exception ex)
		{
			Logger.Log("For presentations: " + act + ": " + ex.Message);
		}
	}

	// A screen came, went or has another size. Each looks for its own; what does not run has nothing to look for.
	internal static void ScreensChanged()
	{
		foreach (Action look in new Action[] { ShowBreak.ScreensChanged, ShowWindow.ScreensChanged, ShowLive.ScreensChanged })
		{
			try
			{
				look();
			}
			catch (Exception ex)
			{
				Logger.Log("For presentations: the screens changed: " + ex.Message);
			}
		}
	}

	// ----- the rows of a menu: none at all while the tools are off

	internal static MenuItem? Menu() => !On || !Mine ? null : TaskbarContextMenu.Sub(Name, Glyph, All.Select(t => (object)Row(t.Act)).ToArray());

	private static MenuItem Row(ShowAct act)
	{
		var tool = Of(act);
		MenuItem row = TaskbarContextMenu.Leaf(act == ShowAct.Timer && ShowBreak.LeftWords is string left ? tool.Name + ", " + left : tool.Name, tool.Glyph, delegate { Do(act, clicked: true); });
		if (KeyOf(act) is { Is: true } key && !IsTaken(act))
		{
			row.InputGestureText = key.ToString();
		}
		row.ToolTip = tool.Says;
		return row;
	}
}
