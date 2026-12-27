#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Win81Layer;

// --perfprobe <outDir> listeners: Start, Action Center and the desktop menu opened unseen, first with nobody listening
// through UI Automation, then with whatever listens on this PC (a window of 2 x 2 pixels lets it in).
internal static partial class PerfProbeDiagnostics
{
	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

	private static bool Listening() => AutomationPeer.ListenerExists(AutomationEvents.StructureChanged);

	private static async Task RunListeners()
	{
		Surfaces s = await BuildSurfaces(forOpen: true);
		await WaitApps(s, 20000);
		await Delay(1500);
		Window? ac = ActionCenterWindow();
		if (ac != null)
		{
			ac.ShowActivated = false;
			ac.Topmost = false;
			ac.Left = ac.Top = -4600.0;
			NoActivate(ac);
		}
		Window anchor = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Width = 10.0, Height = 10.0, Left = -4600.0, Top = -4600.0 };
		NoActivate(anchor);
		anchor.Show();
		Dictionary<string, object> all = new Dictionary<string, object>();
		foreach (string phase in new[] { "quiet", "listening" })
		{
			if (phase == "listening")
			{
				await LetListenersIn();
			}
			await TypeInStart(s, phase);
			foreach (string name in new[] { "win7", "actioncenter" })
			{
				List<double> call = new List<double>(), frame = new List<double>(), idle = new List<double>();
				for (int i = 0; i < 8; i++)
				{
					(double c, double f, double d) = await OpenToIdle(s, ac, anchor, name);
					if (i > 1)
					{
						call.Add(c);
						frame.Add(f);
						idle.Add(d);
					}
				}
				all[phase + "-" + name] = new { Call = Math.Round(Median(call), 1), Frame = Math.Round(Median(frame), 1), Idle = Math.Round(Median(idle), 1), Listening = Listening() };
				Note($"{phase} {name}: call {Median(call):0.0} ms, first frame {Median(frame):0.0} ms, quiet again {Median(idle):0.0} ms, listening={Listening()}");
			}
		}
		await Menus(anchor);
		Report["listeners"] = all;
		anchor.Close();
	}

	// Letters typed into Start's search: each one gives a new list of results.
	private static async Task TypeInStart(Surfaces s, string phase)
	{
		if (s.Win7 == null)
		{
			return;
		}
		s.Win7.ShowMenu("probe");
		await Delay(300);
		TextBox? box = PcSettingsWindow.Descendants<TextBox>(s.Win7).FirstOrDefault();
		List<double> times = new List<double>();
		foreach (string text in new[] { "c", "ch", "chr", "", "s", "se", "set", "sett", "", "m", "mo", "mou", "" })
		{
			if (box == null)
			{
				break;
			}
			Stopwatch sw = Stopwatch.StartNew();
			box.Text = text;
			await Application.Current.Dispatcher.InvokeAsync(delegate { }, DispatcherPriority.ApplicationIdle);
			times.Add(sw.Elapsed.TotalMilliseconds);
			await Delay(120);
		}
		Note($"{phase} typing in Start: {string.Join(" ", times.Select(t => t.ToString("0")))} ms, listening={Listening()}");
		s.Win7.Dismiss("probe", instant: true);
		await Delay(100);
	}

	private delegate nint SubclassProc(nint hwnd, uint msg, nint w, nint l, nuint id, nuint data);

	[DllImport("comctl32.dll")]
	private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);

	[DllImport("comctl32.dll")]
	private static extern nint DefSubclassProc(nint hwnd, uint msg, nint w, nint l);

	private static readonly SubclassProc Deaf = (hwnd, msg, w, l, _, _) => msg == 0x003D /* WM_GETOBJECT */ ? 0 : DefSubclassProc(hwnd, msg, w, l);

	// Every other opening nobody is told of, so that both kinds are measured under the same conditions.
	private static async Task Menus(Window anchor)
	{
		System.Reflection.FieldInfo? table = typeof(AutomationPeer).Assembly.GetType("MS.Internal.Automation.EventMap")?.GetField("_eventsTable", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
		Note("listener table found: " + (table != null));
		string exe = Environment.ProcessPath ?? "Win81Layer.exe";
		foreach ((string name, Func<ContextMenu> build) in new (string, Func<ContextMenu>)[] { ("desktop menu", () => DesktopContextMenu.Build()), ("file menu", () => FileContextMenu.Build(exe, isDir: false)) })
		{
			Dictionary<string, List<double>> t = new Dictionary<string, List<double>>();
			int heard = 0;
			for (int i = 0; i < 16; i++)
			{
				bool deaf = i % 2 == 0;
				if (deaf)
				{
					table?.SetValue(null, null);
				}
				ContextMenu menu = build();
				void Hide(object sender, RoutedEventArgs e)
				{
					if ((sender is MenuItem m ? PresentationSource.FromVisual(m.ItemContainerGenerator.ContainerFromIndex(0) as System.Windows.Media.Visual ?? m) : PresentationSource.FromVisual(menu)) is HwndSource src)
					{
						int on = 1;
						DwmSetWindowAttribute(src.Handle, 13, ref on, sizeof(int));
						if (deaf)
						{
							SetWindowSubclass(src.Handle, Deaf, 1, 0);
						}
					}
				}
				menu.PlacementTarget = anchor;
				menu.Opened += Hide;
				Stopwatch sw = Stopwatch.StartNew();
				Task frame = NextRender();
				menu.IsOpen = true;
				double call = sw.Elapsed.TotalMilliseconds;
				await frame;
				await Application.Current.Dispatcher.InvokeAsync(delegate { }, DispatcherPriority.ApplicationIdle);
				double idle = sw.Elapsed.TotalMilliseconds;
				await Delay(200);
				heard += !deaf && Listening() ? 1 : 0;
				double subIdle = 0.0;
				if (menu.Items.OfType<MenuItem>().FirstOrDefault(m => m.HasItems) is MenuItem sub)
				{
					sub.SubmenuOpened += Hide;
					sw.Restart();
					frame = NextRender();
					sub.IsSubmenuOpen = true;
					await frame;
					await Application.Current.Dispatcher.InvokeAsync(delegate { }, DispatcherPriority.ApplicationIdle);
					subIdle = sw.Elapsed.TotalMilliseconds;
					await Delay(150);
					sub.SubmenuOpened -= Hide;
				}
				menu.IsOpen = false;
				menu.Opened -= Hide;
				await Delay(80);
				if (i > 3)
				{
					foreach ((string what, double ms) in new[] { ("call", call), ("idle", idle), ("submenu", subIdle) })
					{
						string key = (deaf ? "unheard " : "heard ") + what;
						(t.TryGetValue(key, out List<double>? list) ? list : t[key] = new List<double>()).Add(ms);
					}
				}
			}
			Note($"{name}: {string.Join(", ", t.Select(x => $"{x.Key} {Median(x.Value):0.0}"))} ms (listening in {heard} of 8)");
		}
	}

	private static async Task LetListenersIn()
	{
		Window w = new Window
		{
			WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
			Width = 2.0, Height = 2.0, Left = SystemParameters.PrimaryScreenWidth - 2.0, Top = SystemParameters.PrimaryScreenHeight / 2.0, Content = new Button { Content = "x" }
		};
		NoActivate(w);
		w.Show();
		for (int i = 0; i < 40 && !Listening(); i++)
		{
			await Delay(100);
		}
		w.Close();
		await Delay(300);
	}

	// Milliseconds until the opening call returns, until the first frame, and until the UI thread has nothing left to do.
	private static async Task<(double, double, double)> OpenToIdle(Surfaces s, Window? ac, Window anchor, string name)
	{
		ContextMenu? menu = null;
		RoutedEventHandler cloak = delegate
		{
			if (menu != null && PresentationSource.FromVisual(menu) is HwndSource src)
			{
				int on = 1;
				DwmSetWindowAttribute(src.Handle, 13, ref on, sizeof(int));
			}
		};
		Stopwatch sw = Stopwatch.StartNew();
		Task frame = NextRender();
		if (name == "win7")
		{
			s.Win7?.ShowMenu("probe");
		}
		else if (name == "actioncenter")
		{
			ac?.Show();
		}
		else
		{
			menu = DesktopContextMenu.Build();
			menu.PlacementTarget = anchor;
			menu.Opened += cloak;
			menu.IsOpen = true;
		}
		double call = sw.Elapsed.TotalMilliseconds;
		await frame;
		double first = sw.Elapsed.TotalMilliseconds;
		await Application.Current.Dispatcher.InvokeAsync(delegate { }, DispatcherPriority.ApplicationIdle);
		double idle = sw.Elapsed.TotalMilliseconds;
		await Delay(180);
		if (menu != null)
		{
			menu.IsOpen = false;
			menu.Opened -= cloak;
		}
		else if (name == "win7")
		{
			s.Win7?.Dismiss("probe", instant: true);
		}
		else
		{
			ac?.Hide();
		}
		await Delay(80);
		return (call, first, idle);
	}
}
