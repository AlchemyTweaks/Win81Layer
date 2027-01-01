#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Win81Layer;

// THE CARDS FOR IT. What they share, and the facts of this PC.
//
// Rules for all of them: everything is read away from the window and only while the card can be seen; a card that is covered asks
// for nothing. In the gallery and in the tests every reading is made up. What Windows does not say is called "not known". Where a
// reading comes from stands beside the code that reads it.
internal abstract class TechView : WidgetView
{
	// What a test wants to see instead of the made-up readings: "none", "error" (each kind knows its own words).
	internal string Pretend = "";

	protected Grid Host = new Grid();

	private string? _shown;

	private string _aside = "";

	private DispatcherTimer? _word;

	private bool _reading, _gone, _first = true, _soon;

	// So many short turns are left for a card that stood there unseen until its glass was made.
	private int _looks, _waited;

	internal override bool Titled => true;

	internal override bool OnlyWhenSeen => true;

	// A test lets a card ask as it does on the desktop; what it asks is a fake there.
	internal bool Live;

	// Nothing may be asked of Windows or of the network.
	protected bool Made => !Live && (Sample || SettingsStore.ReadOnlyDiagnostics);

	internal static readonly DateTime MadeNow = new DateTime(2026, 12, 27, 10, 9, 0);

	protected DateTime Now => Made ? MadeNow : DateTime.Now;

	private static readonly ConditionalWeakTable<WidgetItem, object> States = new ConditionalWeakTable<WidgetItem, object>();

	// What a card has read stays when it is built again in another size or style.
	protected T State<T>() where T : class, new() => (T)States.GetValue(Item, static _ => new T());

	// What the user has chosen. Null: he never chose. Empty: he wants none. (WidgetItem.Get says null to both.)
	protected string? Own(string name) => Item.Set.TryGetValue(name, out string? s) ? s : null;

	internal override FrameworkElement Build()
	{
		_shown = null;
		return Host = new Grid { Background = Look.HitOnly };
	}

	// What there is to show without asking: the made-up readings, or what is known already.
	protected abstract void Show();

	// Time to read again. (Never called in the gallery and the tests.)
	protected abstract void Ask();

	protected abstract long Again(long now);

	internal sealed override void Refresh()
	{
		Show();
		if (Made)
		{
			return;
		}
		if (_first)
		{
			// (the first call comes while the card is built: nobody can see it yet, so it asks at its first turn)
			_first = false;
			_soon = true;
			return;
		}
		Ask();
	}

	internal sealed override long Next(long now)
	{
		if (_soon && !Made)
		{
			_soon = false;
			return now + 60;
		}
		long at = Again(now);
		if (at == long.MaxValue || Owner is not { } w || w.Seen())
		{
			_looks = 0;
			return at;
		}
		// (one that waits for its glass is not covered: it can be seen in a moment, and nothing tells it when. Should the glass not come
		// within 15 seconds, it is not looked at so often any more.)
		if (w.Waits)
		{
			_looks = _waited++ < 60 ? 4 : 0;
		}
		if (_looks > 0)
		{
			_looks--;
			return Math.Min(at, now + 250);
		}
		// (a covered card is called when the window over it goes; until then it need not even be looked at)
		return Math.Max(at, now + 60000);
	}

	internal override void Dispose()
	{
		_gone = true;
		_word?.Stop();
	}

	protected bool Gone => _gone;

	// One reading at a time, away from the window. always: what comes after it in any case, also when the reading failed or the card was
	// built again meanwhile. What other cards, or the next one in this place, wait for belongs there.
	protected void Read<T>(Func<T> read, Action<T> then, Action? always = null) => Later(() => Task.FromResult(read()), then, always);

	protected void Later<T>(Func<Task<T>> read, Action<T> then, Action? always = null)
	{
		if (_reading)
		{
			return;
		}
		_reading = true;
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		string kind = Item.Kind;
		Task.Run(async delegate
		{
			T got = default!;
			bool ok = false;
			try
			{
				got = await read().ConfigureAwait(false);
				ok = true;
			}
			catch (Exception ex)
			{
				Logger.Log("Widgets: " + kind + ": " + ex.Message);
			}
			_ = ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				_reading = false;
				try
				{
					if (ok && !_gone)
					{
						then(got);
					}
				}
				finally
				{
					always?.Invoke();
				}
			});
		});
	}

	// New content, only when it is another one than what stands there.
	protected void Fill(string key, Func<FrameworkElement> make)
	{
		if (key == _shown)
		{
			return;
		}
		_shown = key;
		Host.Children.Clear();
		Host.Children.Add(make());
	}

	// The card has changed by the user's own choice: kept, and shown at once.
	protected void Chosen()
	{
		Changed?.Invoke();
		_shown = null;
		Show();
		if (!Made)
		{
			Ask();
			Owner?.Soon();
		}
	}

	// ----- a word beside the name

	protected void Beside(string text)
	{
		_aside = text;
		if (_word is not { IsEnabled: true })
		{
			Aside(text);
		}
	}

	// Said for two seconds in place of what stands there.
	protected void Say(string text)
	{
		Aside(text);
		if (_word == null)
		{
			_word = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2.0) };
			_word.Tick += delegate
			{
				_word!.Stop();
				Aside(_aside);
			};
		}
		_word.Stop();
		_word.Start();
	}

	protected void Copy(string text)
	{
		if (Made)
		{
			return;
		}
		try
		{
			Clipboard.SetText(text);
			Say("Copied");
		}
		catch (ExternalException)   // another program holds the clipboard at this moment
		{
			Say("Clipboard is busy");
		}
	}

	protected void Open(string path, string? args = null, bool admin = false)
	{
		if (Made)
		{
			return;
		}
		ShellLaunch.Run(delegate
		{
			if (!AppLauncher.TryLaunch(path, args, null, admin, out string? error))
			{
				Logger.Log("Widgets: not opened: " + error);
			}
		});
	}

	// ----- pieces

	// A name and its value on one line that can be pressed; a press copies the value unless it does something else.
	protected FrameworkElement Line(string name, string value, bool first = false, string? tip = null, string? copy = null, Brush? ink = null, Action? click = null, string? does = null)
	{
		TextBlock v = Text(value, Tone.Normal, ink, Tone.Tiles ? FontWeights.Normal : FontWeights.Medium);
		FrameworkElement line = Fact(name, v, first);
		FrameworkElement p = Press(Put(line, 6.0, 0.0, 6.0), does ?? "Copy: " + name, click ?? delegate { Copy(copy ?? value); }, tip: false);
		p.ToolTip = (tip ?? name + ": " + value) + (click == null ? "\nClick to copy." : "");
		return Put(p, -6.0, 0.0, -6.0);
	}

	// Good: a tick. Bad: a warning. Otherwise a quiet dash. The sign says it without its colour.
	protected TextBlock Mark(bool? good, double size = 13.0) => Glyph(good == true ? 0xE73E : good == false ? 0xE7BA : 0xE738, size, good == true ? Tone.Good : good == false ? Tone.Hot : Tone.Ink2);

	protected FrameworkElement Said(bool? good, string text, double size = 0.0)
	{
		DockPanel d = new DockPanel();
		d.Children.Add(To(Put(Mark(good, Tone.Small + 1.0), 0.0, 1.0, 6.0, down: VerticalAlignment.Center), Dock.Left));
		d.Children.Add(Put(Text(text, size > 0.0 ? size : Tone.Small + 1.0, good == false && !Tone.Tiles ? Tone.Hot : Tone.Ink), down: VerticalAlignment.Center));
		return d;
	}

	// Nothing there, and what can be done about it: one or two buttons.
	protected FrameworkElement Offer(int glyph, string says, params (string Word, Action Click)[] what)
	{
		bool small = Size == "S";
		StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		if (Size == "L")
		{
			s.Children.Add(Put(Glyph(glyph, 24.0), 0.0, 0.0, 0.0, 7.0));
		}
		TextBlock t = Sentence(says, small ? Tone.Small + 1.0 : Tone.Normal, Tone.Ink);
		t.FontWeight = Strong;
		s.Children.Add(t);
		StackPanel keys = new StackPanel { Orientation = small ? Orientation.Vertical : Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0.0, small ? 4.0 : 6.0, 0.0, 0.0) };
		foreach ((string word, Action click) in what)
		{
			FrameworkElement key = Press(Put(Text(word, small ? Tone.Small + 1.0 : Tone.Normal, Tone.Tiles ? Tone.Ink : Tone.Accent, Strong, HorizontalAlignment.Center), small ? 8.0 : 14.0, small ? 3.0 : 4.0, small ? 8.0 : 14.0, small ? 3.0 : 5.0), word, delegate
			{
				if (!Made)
				{
					click();
				}
			}, 14.0, Tone.Lift, tip: false);
			keys.Children.Add(Put(key, small ? 0.0 : 4.0, small ? 4.0 : 0.0, small ? 0.0 : 4.0));
		}
		s.Children.Add(keys);
		return s;
	}

	protected static bool Ctrl => (Keyboard.Modifiers & ModifierKeys.Control) != 0;

	// ----- words

	// Between two facts on one line.
	internal const string Mid = "  \u00B7  ";

	// Days and hours, hours and minutes, minutes: two units at most.
	internal static string Span(TimeSpan t) => t.TotalDays >= 1.0 ? (int)t.TotalDays + " d " + t.Hours + " h" : t.TotalHours >= 1.0 ? t.Hours + " h " + t.Minutes + " min" : Math.Max(0, t.Minutes) + " min";

	// The time between two moments of this PC's clock, also when summer time begins or ends between them.
	internal static TimeSpan Between(DateTime from, DateTime to) => to.ToUniversalTime() - from.ToUniversalTime();

	// "Fri 1 Jan, 15:53"; with the year when it is not this one.
	internal static string When(DateTime t, DateTime now) => t.ToString(t.Year == now.Year ? "ddd d MMM, HH:mm" : "d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

	internal static string Long(DateTime t) => t.ToString("dddd d MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture);

	internal static string Exact(DateTime t) => t.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

	internal static string N(double v, string format = "0.#") => v.ToString(format, CultureInfo.InvariantCulture);
}

// ===== this PC's facts

// How Windows ended the last time it did not end by itself. When: the moment it started again.
internal sealed record PcEnd(DateTime When, uint Code, string[] More, bool Held, bool Asleep)
{
	// The stop codes one meets, named as in Microsoft's list of them (bugcodes.h; "Bug check code reference").
	private static readonly Dictionary<uint, string> Names = new Dictionary<uint, string>
	{
		[0x0A] = "IRQL_NOT_LESS_OR_EQUAL", [0x19] = "BAD_POOL_HEADER", [0x1A] = "MEMORY_MANAGEMENT", [0x1E] = "KMODE_EXCEPTION_NOT_HANDLED", [0x24] = "NTFS_FILE_SYSTEM", [0x3B] = "SYSTEM_SERVICE_EXCEPTION",
		[0x50] = "PAGE_FAULT_IN_NONPAGED_AREA", [0x51] = "REGISTRY_ERROR", [0x74] = "BAD_SYSTEM_CONFIG_INFO", [0x7A] = "KERNEL_DATA_INPAGE_ERROR", [0x7B] = "INACCESSIBLE_BOOT_DEVICE", [0x7E] = "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED",
		[0x7F] = "UNEXPECTED_KERNEL_MODE_TRAP", [0x9F] = "DRIVER_POWER_STATE_FAILURE", [0xA0] = "INTERNAL_POWER_ERROR", [0xBE] = "ATTEMPTED_WRITE_TO_READONLY_MEMORY", [0xC2] = "BAD_POOL_CALLER", [0xC4] = "DRIVER_VERIFIER_DETECTED_VIOLATION",
		[0xC5] = "DRIVER_CORRUPTED_EXPOOL", [0xD1] = "DRIVER_IRQL_NOT_LESS_OR_EQUAL", [0xE2] = "MANUALLY_INITIATED_CRASH", [0xEF] = "CRITICAL_PROCESS_DIED", [0xF7] = "DRIVER_OVERRAN_STACK_BUFFER", [0xFC] = "ATTEMPTED_EXECUTE_OF_NOEXECUTE_MEMORY",
		[0x101] = "CLOCK_WATCHDOG_TIMEOUT", [0x109] = "CRITICAL_STRUCTURE_CORRUPTION", [0x10D] = "WDF_VIOLATION", [0x10E] = "VIDEO_MEMORY_MANAGEMENT_INTERNAL", [0x113] = "VIDEO_DXGKRNL_FATAL_ERROR", [0x116] = "VIDEO_TDR_FAILURE",
		[0x119] = "VIDEO_SCHEDULER_INTERNAL_ERROR", [0x124] = "WHEA_UNCORRECTABLE_ERROR", [0x133] = "DPC_WATCHDOG_VIOLATION", [0x139] = "KERNEL_SECURITY_CHECK_FAILURE", [0x13A] = "KERNEL_MODE_HEAP_CORRUPTION", [0x144] = "BUGCODE_USB3_DRIVER",
		[0x154] = "UNEXPECTED_STORE_EXCEPTION", [0x18B] = "SECURE_KERNEL_ERROR", [0x1C8] = "MANUALLY_INITIATED_POWER_BUTTON_HOLD", [0x20001] = "HYPERVISOR_ERROR"
	};

	internal static string NameOf(uint code) => Names.GetValueOrDefault(code, "");

	// Event 41 of Kernel-Power, written at the start after an end without a shutdown. Its values are described in "Event ID 41: The
	// system has rebooted without cleanly shutting down first": the stop code is a decimal number, 0 when there was none, and a
	// power button that was held leaves the moment it was pressed.
	internal static PcEnd? Read(string xml)
	{
		try
		{
			XElement root = XElement.Parse(xml);
			XNamespace n = root.Name.Namespace;
			string? at = root.Element(n + "System")?.Element(n + "TimeCreated")?.Attribute("SystemTime")?.Value;
			Dictionary<string, string> data = new Dictionary<string, string>(StringComparer.Ordinal);
			foreach (XElement d in root.Element(n + "EventData")?.Elements(n + "Data") ?? Enumerable.Empty<XElement>())
			{
				if (d.Attribute("Name")?.Value is string name)
				{
					data[name] = d.Value.Trim();
				}
			}
			if (!DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime t))
			{
				return null;
			}
			uint.TryParse(data.GetValueOrDefault("BugcheckCode"), NumberStyles.None, CultureInfo.InvariantCulture, out uint code);
			bool held = ulong.TryParse(data.GetValueOrDefault("PowerButtonTimestamp"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong pressed) && pressed != 0uL || data.GetValueOrDefault("LongPowerButtonPressDetected") == "true";
			bool asleep = data.GetValueOrDefault("SleepInProgress") is string s && s != "0" && s != "false";
			return new PcEnd(t.ToLocalTime(), code, Enumerable.Range(1, 4).Select(i => data.GetValueOrDefault("BugcheckParameter" + i, "")).ToArray(), held, asleep);
		}
		catch (System.Xml.XmlException)
		{
			return null;
		}
	}

	// Event 1001 of WER-SystemErrorReporting: "0x0000003b (0x..., 0x..., 0x..., 0x...)". Event 41 does not always have the code.
	internal static (uint Code, string[] More)? Stop(string? says)
	{
		int open = says?.IndexOf('(') ?? -1;
		string code = (open > 0 ? says!.Substring(0, open) : says ?? "").Trim();
		if (!code.StartsWith("0x", StringComparison.OrdinalIgnoreCase) || !uint.TryParse(code.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint c) || c == 0u)
		{
			return null;
		}
		return (c, open > 0 ? says!.Substring(open + 1).TrimEnd(')', ' ').Split(',', StringSplitOptions.TrimEntries) : Array.Empty<string>());
	}

	internal string Short => Code != 0u ? "0x" + Code.ToString("X") : Held ? "power button" : "no stop code";

	internal string Why => Code != 0u ? "Stop code 0x" + Code.ToString("X") + (NameOf(Code) is { Length: > 0 } n ? " " + n : "") + (More.Any(m => m.Length > 0) ? " (" + string.Join(", ", More.Where(m => m.Length > 0)) + ")" : "")
		: Held ? "The power button was held down." : "No stop code: the power was lost, it was reset, or Windows hung." + (Asleep ? " It was going to sleep or waking up." : "");
}

internal sealed class PcFacts
{
	internal string Name = "", Edition = "", Version = "", Build = "", Model = "", Board = "", Maker = "", Bios = "", Processor = "", Memory = "", Certificates = "";

	// Started: made up. On a real PC it is worked out anew each time it is shown, see Runs.
	internal DateTime? Installed, Started, BiosDate, LogFrom;

	internal bool? Uefi, SecureBoot, FastStart, Tpm;

	internal string TpmVersion = "";

	// Null: the log could not be read.
	internal bool LogRead;

	internal PcEnd? Last;

	// Why Windows wants a restart; and files that are replaced or deleted at the next one.
	internal List<string> Waits = new List<string>();

	internal List<string> Files = new List<string>();

	// The clock, and how long Windows has run (GetTickCount64: the time since it started, sleep included).
	internal static Func<(DateTime Utc, long Ms)> Clock = static () => (DateTime.UtcNow, Environment.TickCount64);

	// When Windows started, and how long ago. The clock may be put right, or change to summer time, while these facts are kept: what has
	// run does not change by that, so the start is worked out from it each time and not kept.
	internal (DateTime Began, TimeSpan Up)? Runs(DateTime now)
	{
		if (Started is DateTime s)
		{
			return (s, TechView.Between(s, now));
		}
		if (!_read)
		{
			return null;
		}
		(DateTime utc, long ms) = Clock();
		return (utc.AddMilliseconds(-ms).ToLocalTime(), TimeSpan.FromMilliseconds(ms));
	}

	private bool _read;

	// As if they had been read on this PC, for the tests.
	internal PcFacts AsRead()
	{
		(Started, _read) = (null, true);
		return this;
	}

	// ----- words

	internal string RestartShort => Waits.Count > 0 ? Waits.Count == 1 ? Waits[0] : Waits.Count + " reasons" : Files.Count > 0 ? "Not needed, " + FilesWord : "Not needed";

	private string FilesWord => Files.Count == 1 ? "1 file waits" : Files.Count + " files wait";

	internal string RestartLong
	{
		get
		{
			StringBuilder b = new StringBuilder(Waits.Count > 0 ? "Windows waits for a restart: " + string.Join(", ", Waits) + "." : "Windows does not wait for a restart.");
			if (Files.Count > 0)
			{
				b.Append(Files.Count == 1 ? "\nAt the next start one file is replaced or deleted:" : "\nAt the next start " + Files.Count + " files are replaced or deleted:");
				foreach (string f in Files.Take(4))
				{
					b.Append("\n  ").Append(f);
				}
				if (Files.Count > 4)
				{
					b.Append("\n  and ").Append(Files.Count - 4).Append(" more");
				}
			}
			return b.ToString();
		}
	}

	internal string SecureWord => SecureBoot switch { true => "On", false => "Off", _ => Uefi == false ? "Not with legacy BIOS" : "Not known" };

	internal string TpmWord => Tpm switch { true => TpmVersion, false => "None, or off in the firmware", _ => "Not known" };

	internal string BiosWord => Bios.Length == 0 ? "Not known" : Bios + (BiosDate is DateTime d ? TechView.Mid + d.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "");

	internal string Text(DateTime now)
	{
		StringBuilder b = new StringBuilder();
		void Add(string name, string value)
		{
			if (value.Length > 0)
			{
				b.Append(name).Append(": ").AppendLine(value);
			}
		}
		Add("PC", Name);
		Add("Windows", Edition + (Version.Length > 0 ? " " + Version : "") + ", build " + Build);
		Add("Installed or upgraded", Installed is DateTime i ? TechView.Exact(i) : "not known");
		Add("Started", Runs(now) is { } r ? TechView.Exact(r.Began) + ", up " + TechView.Span(r.Up) : "not known");
		Add("Fast startup", FastStart switch { true => "on", false => "off", _ => "not known" });
		Add("Restart pending", Waits.Count > 0 ? "yes, " + string.Join(", ", Waits) : "no");
		if (Files.Count > 0)
		{
			Add("Files replaced or deleted at the next start", Files.Count.ToString(CultureInfo.InvariantCulture));
		}
		Add("Last unexpected restart", Last is PcEnd e ? TechView.Exact(e.When) + ", " + e.Why.TrimEnd('.') : !LogRead ? "not known" : "none in the log" + (LogFrom is DateTime f ? ", which begins on " + TechView.Exact(f) : ""));
		Add("Model", string.Join(" ", new[] { Maker, Model }.Where(x => x.Length > 0)));
		Add("Board", Board);
		Add("BIOS", Bios.Length == 0 ? "not known" : Bios + (BiosDate is DateTime d ? " of " + d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : ""));
		Add("Firmware", Uefi switch { true => "UEFI", false => "legacy BIOS", _ => "not known" });
		Add("Secure Boot", SecureWord.ToLowerInvariant());
		Add("Secure Boot certificates of 2023", Certificates);
		Add("TPM", Tpm == true ? TpmVersion : TpmWord.ToLowerInvariant());
		Add("Processor", Processor);
		Add("Memory", Memory);
		return b.ToString().TrimEnd();
	}

	// ----- reading

	private const string Current = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", Session = @"SYSTEM\CurrentControlSet\Control\Session Manager", Firmware = @"HARDWARE\DESCRIPTION\System\BIOS", Secure = @"SYSTEM\CurrentControlSet\Control\SecureBoot";

	private static object? Value(string key, string name)
	{
		try
		{
			using RegistryKey? k = Registry.LocalMachine.OpenSubKey(key);
			return k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
		}
		catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
		{
			return null;
		}
	}

	private static string Word(string key, string name) => (Value(key, name) as string)?.Trim() ?? "";

	// Everything but what changes while Windows runs: read once.
	internal static PcFacts Read()
	{
		PcFacts f = new PcFacts { Name = Environment.MachineName, Processor = SystemInfo.Processor, Memory = SystemInfo.InstalledRam, _read = true };
		// the same values winver shows
		string build = Word(Current, "CurrentBuild");
		int.TryParse(build, NumberStyles.None, CultureInfo.InvariantCulture, out int number);
		f.Edition = SystemInfo.EditionName(Word(Current, "ProductName"), number);
		f.Version = Word(Current, "DisplayVersion");
		f.Build = build + (Value(Current, "UBR") is int ubr ? "." + ubr : "");
		f.Installed = Value(Current, "InstallDate") is int at && at > 0 ? DateTimeOffset.FromUnixTimeSeconds(at).LocalDateTime : null;
		// "Fast startup" needs the switch and a hibernation file (SYSTEM_POWER_CAPABILITIES.HiberFilePresent)
		f.FastStart = Hibernates() is bool can ? can && Value(Session + @"\Power", "HiberbootEnabled") is 1 : null;
		// Windows copies these from the firmware's SMBIOS tables at every start; the date there is always month/day/year
		f.Maker = Word(Firmware, "SystemManufacturer");
		f.Model = Word(Firmware, "SystemProductName");
		f.Board = string.Join(" ", new[] { Word(Firmware, "BaseBoardManufacturer"), Word(Firmware, "BaseBoardProduct") }.Where(x => x.Length > 0));
		f.Bios = Word(Firmware, "BIOSVersion");
		f.BiosDate = Day(Word(Firmware, "BIOSReleaseDate"));
		f.Uefi = GetFirmwareType(out int type) && type is 1 or 2 ? type == 2 : null;
		f.SecureBoot = Value(Secure + @"\State", "UEFISecureBootEnabled") is int on ? on != 0 : null;
		// Microsoft's own sign of how far the change to the certificates of 2023 is ("Registry key updates for Secure Boot")
		f.Certificates = f.Uefi == false ? "" : Word(Secure + @"\Servicing", "UEFICA2023Status") switch { "Updated" => "in place", "InProgress" => "on their way", "NotStarted" => "not yet", _ => "" };
		ReadTpm(f);
		ReadEnd(f);
		f.ReadWaits();
		return f;
	}

	internal static DateTime? Day(string date) => DateTime.TryParseExact(date, new[] { "MM/dd/yyyy", "MM/dd/yy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d) ? d : null;

	// The places Microsoft's own PendingReboot resource for PowerShell asks: servicing, Windows Update, a new name of the PC, and the
	// files of MoveFileEx(MOVEFILE_DELAY_UNTIL_REBOOT).
	internal void ReadWaits()
	{
		List<string> waits = new List<string>();
		const string now = @"SOFTWARE\Microsoft\Windows\CurrentVersion\", name = @"SYSTEM\CurrentControlSet\Control\ComputerName\";
		if (Exists(now + @"WindowsUpdate\Auto Update\RebootRequired"))
		{
			waits.Add("Windows Update");
		}
		if (Exists(now + @"Component Based Servicing\RebootPending"))
		{
			waits.Add("Windows servicing");
		}
		string active = Word(name + "ActiveComputerName", "ComputerName"), next = Word(name + "ComputerName", "ComputerName");
		if (active.Length > 0 && next.Length > 0 && !string.Equals(active, next, StringComparison.OrdinalIgnoreCase))
		{
			waits.Add("new PC name");
		}
		Files = Moves(Value(Session, "PendingFileRenameOperations") as string[]).Concat(Moves(Value(Session, "PendingFileRenameOperations2") as string[])).ToList();
		Waits = waits;
	}

	private static bool Exists(string key)
	{
		try
		{
			using RegistryKey? k = Registry.LocalMachine.OpenSubKey(key);
			return k != null;
		}
		catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
		{
			return false;
		}
	}

	// Pairs of lines: the file, and where it goes (empty: it is deleted). "\??\" stands before a path, "!" before a place to replace.
	internal static List<string> Moves(string[]? pairs)
	{
		List<string> all = new List<string>();
		for (int i = 0; pairs != null && i < pairs.Length; i += 2)
		{
			string from = Plain(pairs[i]), to = i + 1 < pairs.Length ? Plain(pairs[i + 1]) : "";
			if (from.Length > 0)
			{
				all.Add(to.Length > 0 ? to : from);
			}
		}
		return all;

		static string Plain(string p)
		{
			p = p.TrimStart('!');
			return p.StartsWith(@"\??\", StringComparison.Ordinal) ? p.Substring(4) : p;
		}
	}

	private static void ReadTpm(PcFacts f)
	{
		try
		{
			uint[] info = new uint[4];
			info[0] = 1u;
			uint r = Tbsi_GetDeviceInfo(16u, info);
			if (r == 0u && info[1] is 1u or 2u)
			{
				(f.Tpm, f.TpmVersion) = (true, info[1] == 2u ? "2.0" : "1.2");
			}
			else if (r == 0x8028400Fu)   // TBS_E_TPM_NOT_FOUND
			{
				f.Tpm = false;
			}
		}
		catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
		{
		}
	}

	private static void ReadEnd(PcFacts f)
	{
		try
		{
			using (EventLogReader last = new EventLogReader(new EventLogQuery("System", PathType.LogName, "*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41]]") { ReverseDirection = true }))
			using (EventRecord? e = last.ReadEvent())
			{
				f.Last = e == null ? null : PcEnd.Read(e.ToXml());
			}
			if (f.Last is { Code: 0u } end)
			{
				// (the report of a blue screen is written a little later than event 41, in the same start)
				string from = end.When.ToUniversalTime().AddMinutes(-2.0).ToString("o", CultureInfo.InvariantCulture), to = end.When.ToUniversalTime().AddMinutes(20.0).ToString("o", CultureInfo.InvariantCulture);
				using EventLogReader stop = new EventLogReader(new EventLogQuery("System", PathType.LogName, "*[System[Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001 and TimeCreated[@SystemTime>='" + from + "' and @SystemTime<='" + to + "']]]"));
				using EventRecord? e = stop.ReadEvent();
				if (e is { Properties.Count: > 0 } && PcEnd.Stop(e.Properties[0].Value as string) is { } s)
				{
					f.Last = end with { Code = s.Code, More = s.More };
				}
			}
			using (EventLogReader first = new EventLogReader(new EventLogQuery("System", PathType.LogName)))
			using (EventRecord? e = first.ReadEvent())
			{
				f.LogFrom = e?.TimeCreated;
			}
			f.LogRead = true;
		}
		catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException)
		{
			Logger.Log("Widgets: the System log: " + ex.Message);
		}
	}

	// GetPwrCapabilities; the ninth byte of its answer is HiberFilePresent.
	private static unsafe bool? Hibernates()
	{
		byte* b = stackalloc byte[128];
		return GetPwrCapabilities(b) ? b[8] != 0 : null;
	}

	[DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetFirmwareType(out int type);

	[DllImport("powrprof.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)] private static extern unsafe bool GetPwrCapabilities(byte* caps);

	[DllImport("tbs.dll")] private static extern uint Tbsi_GetDeviceInfo(uint size, [In, Out] uint[] info);

	// ----- made up

	internal static PcFacts MadeUp(string state)
	{
		PcFacts f = new PcFacts
		{
			Name = "WORKSTATION", Edition = "Windows 11 Pro", Version = "25H2", Build = "26200.7462", Maker = "Contoso", Model = "Desk 14", Board = "Contoso B760", Bios = "F12", Processor = "Contoso 8-core", Memory = "32 GB", Certificates = "in place",
			Installed = new DateTime(2026, 9, 14, 11, 20, 0), Started = new DateTime(2026, 12, 25, 6, 2, 0), BiosDate = new DateTime(2026, 6, 10), LogFrom = new DateTime(2026, 10, 2, 8, 0, 0),
			Uefi = true, SecureBoot = true, FastStart = false, Tpm = true, TpmVersion = "2.0", LogRead = true, Last = new PcEnd(new DateTime(2026, 12, 19, 21, 47, 0), 0x133u, new[] { "0x1", "0x1e00", "0xfffff8034d8fb320", "0x0" }, false, false)
		};
		if (state == "waits")
		{
			f.Waits.AddRange(new[] { "Windows Update", "Windows servicing" });
			f.Files.AddRange(new[] { @"C:\Windows\System32\drivers\sample.sys", @"C:\Program Files\Sample\sample.dll", @"C:\Windows\Temp\a.tmp" });
		}
		else if (state == "none")
		{
			f = new PcFacts { Name = "WORKSTATION", Edition = "Windows 11 Pro", Version = "25H2", Build = "26200.7462", Started = new DateTime(2026, 12, 27, 9, 51, 0) };
		}
		return f;
	}
}

internal sealed class PcView : TechView
{
	// Shared by all cards of this kind: nothing of it changes while Windows runs but what waits for a restart.
	private static PcFacts? _facts;

	private static long _asked;

	protected override void Show()
	{
		PcFacts? f = Made ? PcFacts.MadeUp(Pretend) : _facts;
		if (f == null)
		{
			return;
		}
		(DateTime Began, TimeSpan Up)? runs = f.Runs(Now);
		string up = runs is { } r ? TechView.Span(r.Up) : "not known";
		Fill(up + "|" + (runs is { } b ? Exact(b.Began) : "") + "|" + f.Waits.Count + "|" + f.Files.Count, () => Size == "S" ? Small(f, up) : Lines(f, up, runs?.Began));
	}

	protected override void Ask()
	{
		long now = Environment.TickCount64;
		if (_facts != null && now - _asked < 300000)
		{
			return;
		}
		_asked = now;
		PcFacts? had = _facts;
		Read(delegate
		{
			if (had == null)
			{
				return PcFacts.Read();
			}
			had.ReadWaits();
			return had;
		}, delegate(PcFacts f)
		{
			_facts = f;
			Show();
		});
	}

	protected override long Again(long now) => _facts == null ? now + 2000 : NextMinute(now);

	private FrameworkElement Small(PcFacts f, string up)
	{
		StackPanel top = new StackPanel { Children = { Text(f.Edition, Tone.Normal, weight: Strong), Put(Even(Text(f.Version + Mid + f.Build, Tone.Small, Tone.Ink2)), 0.0, 1.0) } };
		StackPanel foot = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { Text("Up " + up, Tone.Small + 1.0), Put(Said(f.Waits.Count == 0, f.Waits.Count == 0 ? "No restart needed" : "Restart pending"), 0.0, 5.0) } };
		FrameworkElement p = Press(Put(new Grid { Children = { top, foot } }, 6.0, 3.0, 6.0, 3.0), "Copy all facts of this PC as text", delegate { Copy(f.Text(Now)); }, tip: false);
		p.ToolTip = f.RestartLong + "\nClick to copy all facts as text.";
		return Put(p, -6.0, -3.0, -6.0, -3.0);
	}

	private FrameworkElement Lines(PcFacts f, string up, DateTime? began)
	{
		List<UIElement> l = new List<UIElement>();
		bool large = Size == "L";
		string started = began is DateTime s ? When(s, Now) : "not known";
		string windows = f.Edition.StartsWith("Windows ", StringComparison.Ordinal) ? f.Edition.Substring(8) : f.Edition;
		l.Add(Line("Windows", large ? windows + ", " + f.Version : windows + ", " + f.Version + ", " + f.Build, first: true, tip: f.Edition + " " + f.Version + ", build " + f.Build, copy: f.Edition + " " + f.Version + " (" + f.Build + ")"));
		if (large)
		{
			l.Add(Line("Build", f.Build));
			l.Add(Line("Started", started, tip: began is DateTime t ? "Windows started on " + Long(t) + "." + (f.FastStart == true ? "\nFast startup is on: a shutdown does not count, only a restart does." : "") : null));
		}
		l.Add(Line("Up", up, tip: "Since Windows started, on " + (began is DateTime b ? Long(b) : "a day that is not known") + ". Time asleep is counted." + (f.FastStart == true ? "\nFast startup is on: a shutdown does not end it, only a restart does." : "")));
		l.Add(Line("Restart", f.RestartShort, tip: f.RestartLong, copy: f.RestartLong, ink: f.Waits.Count > 0 ? Tone.Hot : null));
		l.Add(f.Last is PcEnd e
			? Line("Unexpected restart", (large ? When(e.When, Now) : e.When.ToString(e.When.Year == Now.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture)) + Mid + e.Short, tip: "Windows ended without a shutdown and started again on " + Long(e.When) + ".\n" + e.Why, copy: Exact(e.When) + "  " + e.Why)
			: Line("Unexpected restart", f.LogRead ? "None in the log" : "Not known", tip: !f.LogRead ? "The System log could not be read." : "No end without a shutdown" + (f.LogFrom is DateTime from ? " since " + Long(from) + ", where the System log begins." : " is in the System log.")));
		if (!large)
		{
			return Rows(l, 4);
		}
		l.Add(Line("BIOS", f.BiosWord, tip: "Board: " + (f.Board.Length > 0 ? f.Board : "not known")));
		l.Add(Line("Secure Boot", f.SecureWord, tip: f.Certificates.Length > 0 ? "Microsoft's Secure Boot certificates of 2023: " + f.Certificates + "." : "Firmware: " + (f.Uefi switch { true => "UEFI", false => "legacy BIOS", _ => "not known" })));
		l.Add(Line("TPM", f.TpmWord));
		DockPanel all = new DockPanel();
		FrameworkElement copy = Chip(0xE8C8, "Copy all as text", "Copy all facts of this PC as text", delegate { Copy(f.Text(Now)); });
		copy.Height = 30.0;
		all.Children.Add(To(Put(copy, 0.0, 8.0), Dock.Bottom));
		all.Children.Add(Rows(l, 9));
		return all;
	}

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Copy all as text", 0xE8C8, delegate { if (_facts is PcFacts f) { Copy(f.Text(Now)); } }));
		m.Items.Add(TaskbarContextMenu.Leaf("System information", 0xE946, delegate { Open("msinfo32.exe"); }));
		m.Items.Add(TaskbarContextMenu.Leaf("About this PC", 0xE7F8, delegate { Open("winver.exe"); }));
	}
}
