#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Win81Layer;

// How long the PC needed for its last start and where the time went, from what Windows keeps anyway: the time the firmware
// reports, when the system came up, when its first programs were made, when the user signed in, and when the bars were ready.
// Two minutes after the desktop one line goes into starts.json (the last 30 are kept), so that a change on the PC can be judged
// by the starts before and after it. Only real starts count: not Windows' Fast Startup, which brings back a saved system, not
// signing out and in, and not a launcher that was started again later.
internal static class LastStart
{
	// All in milliseconds. Waiting is the user's time (the password), not the PC's.
	internal sealed class One
	{
		public DateTime At { get; set; }

		public int Firmware { get; set; }

		public int Drivers { get; set; }

		public int System { get; set; }

		public int Waiting { get; set; }

		public int SignIn { get; set; }

		public int Desktop { get; set; }

		internal int Needed => Firmware + Drivers + System + SignIn + Desktop;

		internal (string Name, int Ms, string Tip)[] Parts => new[]
		{
			("Firmware", Firmware, "From the power button to Windows (BIOS or UEFI, as it reports it)"),
			("Drivers", Drivers, "Windows' core and the drivers that load with it, the antivirus' among them"),
			("System", System, "Windows' own first programs, up to the services"),
			("Sign-in", SignIn, "From the moment you signed in until your desktop's first program"),
			("Desktop", Desktop, "From there until the launcher's bars could be used")
		};
	}

	// File times (100 ns), 0 for unknown.
	internal readonly record struct Moments(long Boot, long First, long Services, long SignedIn, long Desktop, long Ready, int FirmwareMs);

	internal const int Kept = 30;

	internal static string? QaFile;

	private static string FilePath => QaFile ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "starts.json");

	private static long _ready;

	// The bars are there (BootCover).
	internal static void Ready() => Interlocked.CompareExchange(ref _ready, DateTime.UtcNow.ToFileTimeUtc(), 0L);

	// null: this was not a start of the PC, or something does not add up.
	internal static One? From(Moments m)
	{
		static int Ms(long from, long to) => (int)Math.Clamp((to - from) / 10000L, int.MinValue, int.MaxValue);
		if (m.Boot <= 0L || m.First < m.Boot || m.Services < m.First || m.SignedIn < m.Services || m.Desktop < m.SignedIn || m.Ready < m.Desktop)
		{
			return null;
		}
		One o = new One
		{
			At = DateTime.FromFileTimeUtc(m.Boot).ToLocalTime(),
			Firmware = m.FirmwareMs is > 0 and < 600000 ? m.FirmwareMs : 0,
			Drivers = Ms(m.Boot, m.First),
			System = Ms(m.First, m.Services),
			Waiting = Ms(m.Services, m.SignedIn),
			SignIn = Ms(m.SignedIn, m.Desktop),
			Desktop = Ms(m.Desktop, m.Ready)
		};
		return o.Drivers <= 600000 && o.System <= 600000 && o.SignIn <= 600000 && o.Desktop <= 120000 ? o : null;
	}

	internal static List<One> Read()
	{
		try
		{
			return JsonSerializer.Deserialize<List<One>>(File.ReadAllText(FilePath)) ?? new List<One>();
		}
		catch
		{
			return new List<One>();   // none yet
		}
	}

	internal static bool Add(One one)
	{
		List<One> all = Read();
		if (all.Any(o => Math.Abs((o.At - one.At).TotalSeconds) < 30.0))
		{
			return false;   // the launcher was started again in the same start of the PC
		}
		all.Add(one);
		string text = JsonSerializer.Serialize(all.OrderBy(o => o.At).TakeLast(Kept).ToList());
		File.WriteAllText(FilePath + ".tmp", text);
		File.Move(FilePath + ".tmp", FilePath, overwrite: true);
		return true;
	}

	// Once, on a background thread, when the start is long over.
	internal static void Note()
	{
		try
		{
			if (SettingsStore.ReadOnlyDiagnostics || Interlocked.Read(ref _ready) == 0L || From(Ask()) is not One one || !Add(one))
			{
				return;
			}
			Logger.Log("This start of the PC needed " + Seconds(one.Needed) + ": " + string.Join(", ", one.Parts.Select(p => p.Name + " " + Seconds(p.Ms))) + "; waiting for the sign-in " + Seconds(one.Waiting));
		}
		catch (Exception ex)
		{
			Logger.Log("Last start: " + ex.Message);
		}
	}

	internal static unsafe Moments Ask()
	{
		long* times = stackalloc long[6];
		long boot = NtQuerySystemInformation(3, times, 48, out _) == 0 ? times[0] : 0L;
		long first = 0L, services = 0L, desktop = 0L;
		using (ProcessTable t = new ProcessTable())
		{
			ProcessIdToSessionId((uint)Environment.ProcessId, out uint mine);
			if (t.Refresh())
			{
				foreach (ProcessRow r in t.Rows)
				{
					switch (r.Name.ToLowerInvariant())
					{
						case "smss.exe" when r.Session == 0u:
							first = Earlier(first, r.Started);
							break;
						case "services.exe" when r.Session == 0u:
							services = Earlier(services, r.Started);
							break;
						case "sihost.exe" or "explorer.exe" or "win81layer.exe" or "alchemylauncher.exe" when r.Session == mine:
							desktop = Earlier(desktop, r.Started);
							break;
					}
				}
			}
		}
		long signedIn = 0L;
		if (WTSQuerySessionInformationW(0, -1, 24, out nint info, out int size))
		{
			if (size >= 208)
			{
				signedIn = Marshal.ReadInt64(info, 200);   // WTSINFO.LogonTime
			}
			WTSFreeMemory(info);
		}
		int firmware = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "FwPOSTTime", 0) is int f ? f : 0;
		return new Moments(boot, first, services, signedIn, desktop, Interlocked.Read(ref _ready), firmware);
	}

	private static long Earlier(long a, long b) => a == 0L ? b : Math.Min(a, b);

	internal static string Seconds(int ms) => (ms / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s";

	// ---- how it looks: on top of the Activity window's page of what starts with Windows

	internal static FrameworkElement? Card(List<One> starts, Func<string, double, Brush, TextBlock> text, HubPalette pal)
	{
		if (starts.Count == 0)
		{
			return null;
		}
		One last = starts[^1];
		StackPanel card = new StackPanel { Margin = new Thickness(14.0, 12.0, 14.0, 12.0) };
		DockPanel top = new DockPanel();
		TextBlock right = text(last.At.ToString("d MMM, HH:mm", CultureInfo.InvariantCulture), 11.5, pal.Ink2);
		right.VerticalAlignment = VerticalAlignment.Bottom;
		DockPanel.SetDock(right, Dock.Right);
		top.Children.Add(right);
		top.Children.Add(text("Your last start took " + Seconds(last.Needed), 15.0, pal.Ink));
		card.Children.Add(top);
		card.Children.Add(new Bar(last, pal) { Height = 12.0, Margin = new Thickness(0.0, 10.0, 0.0, 8.0) });
		WrapPanel legend = new WrapPanel();
		for (int i = 0; i < last.Parts.Length; i++)
		{
			(string name, int ms, string tip) = last.Parts[i];
			if (ms == 0)
			{
				continue;
			}
			StackPanel one = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0.0, 0.0, 16.0, 2.0), ToolTip = tip, Background = Brushes.Transparent };
			one.Children.Add(new Border { Width = 8.0, Height = 8.0, CornerRadius = new CornerRadius(4.0), Background = Bar.Shade(pal, i), Margin = new Thickness(0.0, 1.0, 6.0, 0.0), VerticalAlignment = VerticalAlignment.Center });
			one.Children.Add(text(name + "  " + Seconds(ms), 12.0, pal.Ink));
			legend.Children.Add(one);
		}
		card.Children.Add(legend);
		TextBlock before = text(Before(starts), 11.5, pal.Ink2);
		before.TextWrapping = TextWrapping.Wrap;
		before.Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
		card.Children.Add(before);
		return card;
	}

	internal static string Before(List<One> starts)
	{
		string wait = "The " + Seconds(starts[^1].Waiting) + " until you signed in are not counted.";
		int[] others = starts.Take(starts.Count - 1).Select(s => s.Needed).OrderBy(n => n).ToArray();
		return others.Length == 0 ? wait + " Later starts are compared with this one."
			: wait + "  " + (others.Length == 1 ? "The one before took " : "The " + others.Length + " before: usually ") + Seconds(others[others.Length / 2]) + (others.Length > 1 ? ", best " + Seconds(others[0]) : "") + ".";
	}

	private sealed class Bar : FrameworkElement
	{
		private static readonly double[] Strong = { 0.28, 0.5, 0.36, 0.95, 0.68 };

		private readonly One _one;

		private readonly HubPalette _pal;

		internal Bar(One one, HubPalette pal)
		{
			_one = one;
			_pal = pal;
			AutomationProperties.SetName(this, string.Join(", ", one.Parts.Select(p => p.Name + " " + Seconds(p.Ms))));
		}

		internal static Brush Shade(HubPalette pal, int i)
		{
			SolidColorBrush b = new SolidColorBrush((pal.SliderFill as SolidColorBrush)?.Color ?? pal.AccentColor) { Opacity = Strong[i] };
			b.Freeze();
			return b;
		}

		protected override void OnRender(DrawingContext dc)
		{
			double w = ActualWidth, h = ActualHeight, r = Look.Premium ? h / 2.0 : 0.0, x = 0.0;
			if (w < 20.0)
			{
				return;
			}
			dc.PushClip(new RectangleGeometry(new Rect(0.0, 0.0, w, h), r, r));
			for (int i = 0; i < _one.Parts.Length; i++)
			{
				double part = w * _one.Parts[i].Ms / Math.Max(1, _one.Needed);
				if (part > 0.0)
				{
					dc.DrawRectangle(Shade(_pal, i), null, new Rect(x, 0.0, Math.Max(1.0, part - 2.0), h));
				}
				x += part;
			}
			dc.Pop();
		}
	}

	[DllImport("ntdll.dll")] private static extern unsafe int NtQuerySystemInformation(int what, void* into, int size, out int got);

	[DllImport("kernel32.dll")] private static extern bool ProcessIdToSessionId(uint pid, out uint session);

	[DllImport("wtsapi32.dll")] private static extern bool WTSQuerySessionInformationW(nint server, int session, int what, out nint info, out int size);

	[DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(nint memory);
}
