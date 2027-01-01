#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Win81Layer;

// ===== watched services

internal sealed record Watched(string Name, string Title, int State, string Start, uint Exit, bool WhenNeeded, bool There = true)
{
	// True: it runs. False: it should and does not. Null: it does not run, and that is as it is set.
	internal bool? Good => !There ? null : State == SvcFacts.Running ? true : SvcFacts.Failed(State, Exit) || State == SvcFacts.Stopped && Start.StartsWith("Automatic", StringComparison.Ordinal) && !WhenNeeded ? false : null;

	internal string StateWord => !There ? "Not on this PC" : State switch { 1 => "Stopped", 2 => "Starting", 3 => "Stopping", 4 => "Running", 5 => "Continuing", 6 => "Pausing", 7 => "Paused", _ => "Not known" };

	internal string StartWord => !There ? "" : Start switch { "Automatic" => "Automatic", "Automatic (later)" => "Automatic, a little later", "By hand" => "By hand", "Off" => "Off", _ => Start } + (WhenNeeded ? ", or when something needs it" : "");

	internal string Long => Title + " (" + Name + ")\n" + StateWord + (SvcFacts.Failed(State, Exit) ? ": " + SvcFacts.Why((int)Exit) : Good == false ? ", though it starts with Windows" : "") + (StartWord.Length > 0 ? "\nStart: " + StartWord : "") + "\nClick to open it in Services.";
}

internal sealed class ServicesView : TechView
{
	private const int Most = 12;

	internal static readonly string[] First = { "Dnscache", "EventLog", "Schedule", "Spooler", "wuauserv", "WSearch", "W32Time" };

	private static readonly Dictionary<string, (string Name, string Title, string Start, bool Needed)> Book = new Dictionary<string, (string, string, string, bool)>(StringComparer.OrdinalIgnoreCase);

	private static long _booked;

	private sealed class Known
	{
		internal Watched[]? All;
	}

	// One name on each line. The services of a user have another ending at every sign-in, so only their beginning is kept: "CDPUserSvc_".
	internal static List<string> Names(string? kept) => kept == null ? First.ToList() : kept.Split('\n', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).Take(Most).ToList();

	internal static string Lasting(string name) => Regex.Match(name, "^(.+_)[0-9a-f]{4,8}$") is { Success: true } m ? m.Groups[1].Value : name;

	internal static string? Named(string kept, IEnumerable<string> all) => kept.EndsWith('_') ? all.FirstOrDefault(n => n.StartsWith(kept, StringComparison.OrdinalIgnoreCase)) : all.FirstOrDefault(n => n.Equals(kept, StringComparison.OrdinalIgnoreCase));

	private List<string> Mine => Names(Item.Get("services"));

	private static Watched[] MadeUp(string state) => state == "error"
		? new[] { new Watched("Spooler", "Print Spooler", 1, "Automatic", 1067u, false), new Watched("WSearch", "Windows Search", 1, "Automatic (later)", 0u, false), new Watched("Dnscache", "DNS Client", 4, "Automatic", 0u, false), new Watched("Contoso", "Contoso", 0, "", 0u, false, false), new Watched("W32Time", "Windows Time", 2, "By hand", 0u, true) }
		: new[] { new Watched("Dnscache", "DNS Client", 4, "Automatic", 0u, false), new Watched("EventLog", "Windows Event Log", 4, "Automatic", 0u, false), new Watched("Schedule", "Task Scheduler", 4, "Automatic", 0u, false), new Watched("Spooler", "Print Spooler", 1, "Automatic", 0u, false), new Watched("wuauserv", "Windows Update", 1, "By hand", 0u, true), new Watched("WSearch", "Windows Search", 4, "Automatic (later)", 0u, false), new Watched("W32Time", "Windows Time", 1, "By hand", 1077u, true) };

	protected override void Show()
	{
		Watched[]? all = Made ? Pretend == "none" ? Array.Empty<Watched>() : MadeUp(Pretend) : Mine.Count == 0 ? Array.Empty<Watched>() : State<Known>().All;
		if (all == null)
		{
			return;
		}
		int bad = all.Count(w => w.Good == false);
		Beside(Size == "S" || all.Length == 0 ? "" : bad > 0 ? bad == 1 ? "1 is down" : bad + " are down" : all.Count(w => w.Good == true) + " run");
		Fill(string.Join("|", all.Select(w => w.Name + w.State + w.Start + w.Exit + w.There)), () => all.Length == 0 ? Empty(0xE9F5, "No services chosen", "", "Choose", Choose) : Size == "S" ? Small(all) : Lines(all));
	}

	protected override void Ask()
	{
		List<string> mine = Mine;
		if (mine.Count == 0)
		{
			return;
		}
		Read(() => Read(mine), delegate(Watched[] all)
		{
			State<Known>().All = all;
			Show();
		});
	}

	// Names, titles and starts from the whole list, which is read again after a minute; their state from Windows for these few only
	// (QueryServiceStatusEx). Only the rights to read them are asked for.
	private static Watched[] Read(List<string> mine)
	{
		lock (Book)
		{
			if (Book.Count == 0 || Environment.TickCount64 - _booked > 60000 || mine.Any(n => !Book.ContainsKey(n)))
			{
				_booked = Environment.TickCount64;
				List<ServiceTable.Service> list = ServiceTable.Read();
				string[] real = mine.Select(n => Named(n, list.Select(s => s.Name)) ?? "").ToArray();
				HashSet<string> needed = SvcFacts.WhenNeeded(real.Where(r => r.Length > 0));
				for (int i = 0; i < mine.Count; i++)
				{
					ServiceTable.Service? s = list.Find(x => x.Name == real[i]);
					Book[mine[i]] = s == null ? ("", mine[i].TrimEnd('_'), "", false) : (s.Name, s.Title, s.Start, needed.Contains(s.Name));
				}
			}
			return mine.Select(delegate(string n)
			{
				(string name, string title, string start, bool needed) = Book[n];
				if (name.Length == 0)
				{
					return new Watched(n, title, 0, "", 0u, false, false);
				}
				(int State, uint Pid, int Takes, uint Exit, uint OwnExit)? st = SvcFacts.Status(name);
				return new Watched(name, title, st?.State ?? 0, start, st?.Exit ?? 0u, needed);
			}).ToArray();
		}
	}

	protected override long Again(long now) => Mine.Count == 0 ? long.MaxValue : now + (State<Known>().All == null ? 1500 : 5000);

	private void Go(Watched w)
	{
		if (!Made)
		{
			SvcWindow.Open(w.There ? w.Name : null);
		}
	}

	private FrameworkElement Small(Watched[] all)
	{
		Watched? bad = all.FirstOrDefault(w => w.Good == false);
		StackPanel s = new StackPanel { VerticalAlignment = Tone.Tiles ? VerticalAlignment.Top : VerticalAlignment.Center };
		s.Children.Add(Figure(all.Count(w => w.Good == true) + "/" + all.Length, 36.0));
		s.Children.Add(Text("services run", Tone.Small + 1.0));
		s.Children.Add(Put(bad != null ? Said(false, bad.Title) : Said(true, "None is down"), 0.0, 6.0));
		FrameworkElement p = Press(Put(s, 6.0, 0.0, 6.0), bad != null ? "Open " + bad.Title + " in Services" : "Open Services", delegate { if (!Made) { SvcWindow.Open(bad?.Name); } }, tip: false);
		p.ToolTip = string.Join("\n", all.Select(w => w.Title + "  " + w.StateWord)) + "\nClick to open " + (bad != null ? bad.Title : "Services") + ".";
		return Put(p, -6.0, 0.0, -6.0);
	}

	private FrameworkElement Lines(Watched[] all)
	{
		int room = Size == "M" ? 4 : Math.Clamp(all.Length, 7, 10);
		// (what is down comes first when there is no room for all)
		IEnumerable<Watched> order = all.Length > room ? all.OrderBy(w => w.Good switch { false => 0, true => 1, _ => 2 }) : all;
		return Rows(order.Take(room).Select(w =>
		{
			DockPanel d = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
			d.Children.Add(To(Put(Mark(w.Good), 0.0, 0.0, 9.0, down: VerticalAlignment.Center), Dock.Left));
			d.Children.Add(To(Put(Text(w.StateWord, Tone.Small, w.Good == false ? Tone.Hot : Tone.Ink2), 10.0, down: VerticalAlignment.Center), Dock.Right));
			d.Children.Add(Text(w.Title, Tone.Normal, weight: w.Good == false ? Strong : null));
			FrameworkElement p = Press(Put(d, 6.0, 0.0, 6.0), w.Title + ": " + w.StateWord, delegate { Go(w); }, tip: false);
			p.ToolTip = w.Long;
			return (UIElement)Put(p, -6.0, 0.0, -6.0);
		}), room);
	}

	private void Choose()
	{
		if (Made)
		{
			return;
		}
		WidgetPick.Open("Services to watch", "Look for a service", () => ServiceTable.Read().GroupBy(s => Lasting(s.Name)).Select(g => new WidgetPick.One(g.Key, g.First().Title, g.Key.TrimEnd('_') + Mid + g.First().StateName)).ToList(),
			() => new HashSet<string>(Mine, StringComparer.OrdinalIgnoreCase), delegate(string name, bool on)
			{
				List<string> l = Mine;
				l.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
				if (on && l.Count < Most)
				{
					l.Add(name);
				}
				Item.Set["services"] = string.Join("\n", l);
				State<Known>().All = State<Known>().All?.Where(w => l.Any(n => Lasting(w.Name).Equals(n, StringComparison.OrdinalIgnoreCase))).ToArray();
				Chosen();
			});
	}

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Choose services\u2026", 0xE9F5, Choose));
		m.Items.Add(TaskbarContextMenu.Leaf("Open Services", 0xE8A7, delegate { if (!Made) { SvcWindow.Open(); } }));
	}
}

// ===== tools: a grid of programs, each with its own picture

// Short: what people who use it call it; it stands under the picture. The whole name is in the hint and in the menu.
internal sealed record TechTool(string Id, string Name, string Short, int Glyph, string? Path, string Tip, Action<bool> Run, bool There = true);

internal abstract class ToolsView : TechView
{
	protected virtual int Most => Size == "L" ? 16 : Size == "M" ? 8 : 4;

	// So many when the user has chosen none.
	protected virtual int Usual => Most;

	// What stands under the tools, and how high it is.
	protected virtual double Foot => 0.0;

	protected virtual FrameworkElement? Strip() => null;

	protected virtual string StripKey => "";

	// All there are, the usual ones first.
	protected abstract List<TechTool>? Tools();

	protected abstract FrameworkElement None();

	// The user's own choice, or the usual order.
	protected HashSet<string>? Picked => Item.Get("tools") is string s ? new HashSet<string>(s.Split(','), StringComparer.Ordinal) : null;

	protected bool Admin => Item.Get("admin") == "1";

	protected override void Show()
	{
		List<TechTool>? all = Tools();
		if (all == null)
		{
			return;
		}
		HashSet<string>? own = Picked;
		List<TechTool> l = (own == null ? all.Take(Usual) : all.Where(t => own.Contains(t.Id))).Take(Most).ToList();
		Fill(Admin + "|" + StripKey + "|" + string.Join("|", l.Select(t => t.Id + t.Path + t.There)), delegate
		{
			FrameworkElement tools = l.Count == 0 ? None() : Grid_(l);
			if (Foot <= 0.0 || Strip() is not { } strip)
			{
				return tools;
			}
			DockPanel d = new DockPanel();
			strip.Height = Foot;
			d.Children.Add(To(strip, Dock.Bottom));
			d.Children.Add(tools);
			return d;
		});
	}

	private FrameworkElement Grid_(List<TechTool> l)
	{
		(int across, int down) = Foot <= 0.0 ? AppsView.Places(Size, l.Count) : (4, Size == "L" ? Math.Max(2, (l.Count + 3) / 4) : 1);
		bool named = Size != "S";
		double high = (Room.Height - Foot) / down, side = Math.Floor(Math.Min(Size == "S" ? 40.0 : Size == "M" ? 34.0 : across == 2 ? 76.0 : across == 3 || down == 2 ? 52.0 : 40.0, high - (named ? 20.0 : 10.0)));
		UniformGrid g = new UniformGrid { Columns = across, Rows = down };
		foreach (TechTool t in l)
		{
			g.Children.Add(Tile(t, side, named));
		}
		return Put(g, -6.0, -4.0, -6.0, Foot > 0.0 ? 0.0 : -4.0);
	}

	private FrameworkElement Tile(TechTool t, double side, bool named)
	{
		StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Opacity = t.There ? 1.0 : 0.62 };
		Image icon = new Image { Width = side, Height = side };
		RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
		// (the sign stands there until the program's own picture has come, and for a program that is not on this PC)
		Border plate = new Border { CornerRadius = new CornerRadius(Tone.Tiles ? 0.0 : Tone.Mac ? side * 0.26 : Tone.Inner), Background = Tone.Lift, BorderBrush = Tone.Line, BorderThickness = new Thickness(Tone.Tiles ? 0.0 : 1.0), Child = Glyph(t.There ? t.Glyph : 0xE896, Math.Round(side * 0.46), t.There ? null : Tone.Ink2) };
		Grid both = new Grid { Width = side, Height = side, HorizontalAlignment = HorizontalAlignment.Center, Children = { plate, icon } };
		s.Children.Add(both);
		if (named)
		{
			s.Children.Add(Put(Text(t.Short, Tone.Small, at: HorizontalAlignment.Center), 1.0, 2.0, 1.0));
		}
		if (!Made && t.There && t.Path != null)
		{
			DependencyPropertyDescriptor d = DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));
			EventHandler? come = null;
			come = delegate
			{
				d.RemoveValueChanged(icon, come);
				plate.Visibility = Visibility.Collapsed;
			};
			d.AddValueChanged(icon, come);
			AppsView.IconLater(new PinnedApp { Name = t.Name, LaunchPath = t.Path, ExePath = t.Path }, icon, (int)Math.Ceiling(side * 1.5));
		}
		FrameworkElement p = Press(s, (t.There ? "Open " : "Get ") + t.Name, delegate
		{
			if (!Made)
			{
				t.Run(Admin || Ctrl);
			}
		}, Tone.Mac ? 12.0 : null, tip: false);
		p.ToolTip = t.Tip;
		return p;
	}

	protected static string Prompt => Path.Combine(Environment.SystemDirectory, "cmd.exe");

	// Straight to Windows, in the program's own folder. (The link of a program of the Store starts that program.)
	protected static void Start(string path, string args, bool admin, string? folder = null) => ShellLaunch.Run(delegate
	{
		try
		{
			AppLauncher.RefreshEnvironment();
			ProcessStartInfo i = new ProcessStartInfo(path, args) { UseShellExecute = true, WorkingDirectory = folder ?? (Path.IsPathRooted(path) ? Path.GetDirectoryName(path)! : "") };
			if (admin)
			{
				i.Verb = "runas";
			}
			Process.Start(i)?.Dispose();
		}
		catch (Win32Exception ex)   // (1223: the user said no to Windows)
		{
			Logger.Log("Widgets: " + path + " not started: " + ex.Message);
		}
	});

	protected void Choices(ContextMenu m, List<TechTool>? all)
	{
		if (all is not { Count: > 0 })
		{
			return;
		}
		HashSet<string> shown = Picked ?? all.Take(Usual).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
		m.Items.Add(TaskbarContextMenu.Sub("Show", 0xE71D, all.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).Select(t => (object)TaskbarContextMenu.Check(t.Name, shown.Contains(t.Id), delegate(bool on)
		{
			List<string> ids = all.Where(x => shown.Contains(x.Id) && x.Id != t.Id).Select(x => x.Id).ToList();
			if (on)
			{
				if (ids.Count >= Most)
				{
					ids.RemoveAt(ids.Count - 1);
				}
				ids.Add(t.Id);
			}
			Item.Set.Remove("tools");
			if (ids.Count > 0)
			{
				Item.Set["tools"] = string.Join(",", ids);
			}
			Chosen();
		})).ToArray()));
	}

	protected MenuItem AdminRow() => TaskbarContextMenu.Check("Always as administrator", Admin, delegate(bool on)
	{
		Item.Set.Remove("admin");
		if (on)
		{
			Item.Set["admin"] = "1";
		}
		Chosen();
	});
}

// ----- Sysinternals

internal static class SysTools
{
	// Id, name, the program's file without its ending, its page at learn.microsoft.com/sysinternals/downloads, sign, what it does.
	internal static readonly (string Id, string Name, string Short, string File, string Page, int Glyph, string Does)[] All =
	{
		("procexp", "Process Explorer", "Procexp", "procexp", "process-explorer", 0xE9D9, "What runs, and what each program has open"), ("procmon", "Process Monitor", "Procmon", "Procmon", "procmon", 0xE7B3, "Files, registry and processes, as they happen"),
		("autoruns", "Autoruns", "Autoruns", "Autoruns", "autoruns", 0xE768, "Everything that starts by itself"), ("tcpview", "TCPView", "TCPView", "tcpview", "tcpview", 0xE968, "Connections and who holds them"),
		("rammap", "RAMMap", "RAMMap", "RAMMap", "rammap", 0xE950, "What the memory of this PC is used for"), ("vmmap", "VMMap", "VMMap", "vmmap", "vmmap", 0xE81E, "What the memory of one program is used for"),
		("zoomit", "ZoomIt", "ZoomIt", "ZoomIt", "zoomit", 0xE8A3, "Zoom, draw and count down on the screen"), ("debugview", "DebugView", "DebugView", "Dbgview", "debugview", 0xEBE8, "What programs and drivers say to a debugger"),
		("winobj", "WinObj", "WinObj", "Winobj", "winobj", 0xE8B7, "The names inside Windows' object manager"), ("accessenum", "AccessEnum", "AccessEnum", "AccessEnum", "accessenum", 0xE8D7, "Who may do what in folders and keys"),
		("bginfo", "BgInfo", "BgInfo", "Bginfo", "bginfo", 0xE946, "Facts of the PC on its wallpaper"), ("disk2vhd", "Disk2vhd", "Disk2vhd", "disk2vhd", "disk2vhd", 0xEDA2, "A disk as a virtual disk"),
		("diskview", "DiskView", "DiskView", "DiskView", "diskview", 0xE8A9, "Where each file lies on the disk"), ("shareenum", "ShareEnum", "ShareEnum", "ShareEnum", "shareenum", 0xE72D, "Shared folders and who may open them"),
		("loadord", "LoadOrder", "LoadOrder", "LoadOrd", "loadorder", 0xE8CB, "The order in which drivers are loaded"), ("rdcman", "RDCMan", "RDCMan", "RDCMan", "rdcman", 0xE8AF, "Many remote desktops in one window")
	};

	internal const string Suite = "https://learn.microsoft.com/sysinternals/downloads/sysinternals-suite", Pages = "https://learn.microsoft.com/sysinternals/downloads/";

	// The one for this processor first. (64: x64. 64a: ARM64.)
	internal static string[] Files(string name, Architecture on) => on switch { Architecture.Arm64 => new[] { name + "64a.exe", name + "64.exe", name + ".exe" }, Architecture.X64 => new[] { name + "64.exe", name + ".exe" }, _ => new[] { name + ".exe" } };

	// Where they usually are: a folder the user has chosen, the search path, the links of winget and of the Store, and the folders
	// people unpack them to.
	internal static List<string> Folders(string? own)
	{
		List<string> all = new List<string>();
		void Add(string? folder)
		{
			try
			{
				folder = Environment.ExpandEnvironmentVariables(folder ?? "").Trim().Trim('"').TrimEnd('\\');
				// (not through the network: a server that is off would be waited for)
				if (folder.Length > 2 && Path.IsPathFullyQualified(folder) && !folder.StartsWith(@"\\", StringComparison.Ordinal) && !all.Contains(folder, StringComparer.OrdinalIgnoreCase) && Directory.Exists(folder))
				{
					all.Add(folder);
				}
			}
			catch (Exception ex) when (ex is ArgumentException or IOException)
			{
			}
		}
		static string Of(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
		Add(own);
		foreach (EnvironmentVariableTarget t in new[] { EnvironmentVariableTarget.Machine, EnvironmentVariableTarget.User })
		{
			foreach (string p in (Environment.GetEnvironmentVariable("PATH", t) ?? "").Split(';'))
			{
				Add(p);
			}
		}
		string local = Of(Environment.SpecialFolder.LocalApplicationData), programs = Of(Environment.SpecialFolder.ProgramFiles), x86 = Of(Environment.SpecialFolder.ProgramFilesX86), home = Of(Environment.SpecialFolder.UserProfile), root = Path.GetPathRoot(Environment.SystemDirectory)!;
		Add(local + @"\Microsoft\WindowsApps");
		foreach (string winget in new[] { local + @"\Microsoft\WinGet", programs + @"\WinGet" })
		{
			Add(winget + @"\Links");
			try
			{
				foreach (string p in Directory.Exists(winget + @"\Packages") ? Directory.EnumerateDirectories(winget + @"\Packages", "Microsoft.Sysinternals.*") : Enumerable.Empty<string>())
				{
					Add(p);
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
			}
		}
		foreach (string at in new[] { root, root + "Tools", programs, x86, home + @"\Downloads", Of(Environment.SpecialFolder.DesktopDirectory), home + @"\Tools", Of(Environment.SpecialFolder.MyDocuments) })
		{
			Add(Path.Combine(at, "Sysinternals"));
			Add(Path.Combine(at, "SysinternalsSuite"));
		}
		Add(root + "Tools");
		Add(Of(Environment.SpecialFolder.CommonApplicationData) + @"\chocolatey\lib\sysinternals\tools");
		Add(home + @"\scoop\apps\sysinternals\current");
		return all;
	}

	// Each tool and where it is. A program that only has the same name is not taken: the file must be Microsoft's.
	internal static Dictionary<string, string> Find(string? own) => Find(Folders(own), RuntimeInformation.OSArchitecture, File.Exists, IsTheirs);

	internal static Dictionary<string, string> Find(List<string> folders, Architecture on, Func<string, bool> there, Func<string, bool> theirs)
	{
		Dictionary<string, string> found = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach ((string id, _, _, string file, _, _, _) in All)
		{
			foreach (string folder in folders)
			{
				if (Files(file, on).Select(f => Path.Combine(folder, f)).FirstOrDefault(p => there(p) && theirs(p)) is string path)
				{
					found[id] = path;
					break;
				}
			}
		}
		return found;
	}

	private static bool IsTheirs(string path)
	{
		if (AppLauncher.IsWindowsAppsPath(path))
		{
			return true;   // (a link of the Store has nothing in it to read; its name is the package's)
		}
		try
		{
			string maker = FileVersionInfo.GetVersionInfo(path).CompanyName ?? "";
			return maker.Contains("Sysinternals", StringComparison.OrdinalIgnoreCase) || maker.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}
}

internal sealed class SysinternalsView : ToolsView
{
	private sealed class Known
	{
		internal Dictionary<string, string>? At;

		internal long Asked;
	}

	private static readonly string[] MadeUpMissing = { "vmmap", "disk2vhd", "rdcman" };

	protected override List<TechTool>? Tools()
	{
		Dictionary<string, string>? at = Made ? Pretend == "none" ? new Dictionary<string, string>() : SysTools.All.Where(t => !MadeUpMissing.Contains(t.Id)).ToDictionary(t => t.Id, t => @"C:\Sysinternals\" + t.File + "64.exe") : State<Known>().At;
		if (at == null)
		{
			return null;
		}
		if (at.Count == 0)
		{
			return new List<TechTool>();
		}
		// (what is there comes first)
		return SysTools.All.OrderBy(t => at.ContainsKey(t.Id) ? 0 : 1).Select(t => at.TryGetValue(t.Id, out string? path)
			? new TechTool(t.Id, t.Name, t.Short, t.Glyph, path, t.Name + "\n" + t.Does + ".\n" + path + (Admin ? "\nClick to start it as administrator." : "\nCtrl and a click: as administrator."), admin => Start(path, "", admin))
			: new TechTool(t.Id, t.Name, t.Short, t.Glyph, null, t.Name + " is not on this PC.\n" + t.Does + ".\nClick to open Microsoft's page where it can be had.", _ => WidgetFeeds.Open(SysTools.Pages + t.Page), false)).ToList();
	}

	protected override FrameworkElement None() => Offer(0xE90F, Size == "S" ? "No Sysinternals tools found" : "No Sysinternals tools found on this PC", ("Get the suite", delegate { WidgetFeeds.Open(SysTools.Suite); }), ("Choose a folder", Folder));

	protected override void Ask()
	{
		Known k = State<Known>();
		if (k.At != null && Environment.TickCount64 - k.Asked < 600000)
		{
			return;
		}
		k.Asked = Environment.TickCount64;
		string? own = Item.Get("folder");
		Read(() => SysTools.Find(own), delegate(Dictionary<string, string> at)
		{
			k.At = at;
			Show();
		});
	}

	// (tools come and go seldom: looked for again after ten minutes, and when the user says so)
	protected override long Again(long now) => now + (State<Known>().At == null ? 1500 : 600000);

	private void Anew()
	{
		State<Known>().Asked = 0;
		State<Known>().At = null;
		Ask();
		Owner?.Soon();
	}

	private void Folder()
	{
		if (Made)
		{
			return;
		}
		Microsoft.Win32.OpenFolderDialog ask = new Microsoft.Win32.OpenFolderDialog { Title = "The folder with the Sysinternals tools", InitialDirectory = Item.Get("folder") ?? "" };
		if (ask.ShowDialog() == true)
		{
			Item.Set["folder"] = ask.FolderName;
			Changed?.Invoke();
			Anew();
		}
	}

	internal override void Menu(ContextMenu m)
	{
		List<TechTool>? all = Tools();
		Choices(m, all);
		m.Items.Add(AdminRow());
		m.Items.Add(TaskbarContextMenu.Leaf("Choose their folder\u2026", 0xE8B7, Folder));
		m.Items.Add(TaskbarContextMenu.Leaf("Look again", 0xE72C, Anew));
		if (State<Known>().At?.Values.FirstOrDefault(p => !AppLauncher.IsWindowsAppsPath(p)) is string one)
		{
			string folder = Path.GetDirectoryName(one)!;
			m.Items.Add(TaskbarContextMenu.Leaf("Command prompt in their folder", 0xE756, delegate { Start(Prompt, "/k cd /d \"" + folder + "\" & title Sysinternals", Admin, folder); }));
		}
		m.Items.Add(TaskbarContextMenu.Leaf("Sysinternals on the web", 0xE774, delegate { WidgetFeeds.Open(SysTools.Pages); }));
	}
}

// ----- Windows ADK, Windows Performance Toolkit and the other kits

internal static class Kits
{
	internal const string Page = "https://learn.microsoft.com/windows-hardware/get-started/adk-install";

	// Where the kits of Windows 10 and 11 are: KitsRoot10, which every one of them writes (in the part of the registry for 32 bits).
	internal static string? Root()
	{
		foreach (RegistryView v in new[] { RegistryView.Registry32, RegistryView.Registry64 })
		{
			try
			{
				using RegistryKey all = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, v);
				using RegistryKey? k = all.OpenSubKey(@"SOFTWARE\Microsoft\Windows Kits\Installed Roots");
				if (k?.GetValue("KitsRoot10") is string root && Directory.Exists(root))
				{
					return root.TrimEnd('\\') + "\\";
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
			{
			}
		}
		return null;
	}

	private const string Wpt = @"Windows Performance Toolkit\", Adk = @"Assessment and Deployment Kit\", Deploy = Adk + @"Deployment Tools\";

	// Id, name, where it is below the root (* stands for the processor: amd64, arm64 or x86; x64 for debuggers), how it is started:
	// "": by itself, "prompt": a command prompt in its folder, "env": a command prompt it has prepared. Usual: shown though it is missing.
	internal static readonly (string Id, string Name, string Short, string At, string How, int Glyph, string Does, bool Usual)[] All =
	{
		("wpa", "Performance Analyzer", "WPA", Wpt + "wpa.exe", "", 0xE9D9, "Reads recordings of Windows (WPA)", true), ("wprui", "Performance Recorder", "WPRUI", Wpt + "WPRUI.exe", "", 0xE7C8, "Makes recordings of Windows, with a window (WPRUI)", true),
		("gpuview", "GPUView", "GPUView", Wpt + @"gpuview\GPUView.exe", "", 0xE7F4, "What the graphics card and its queues do, from a recording", true), ("xperf", "Xperf prompt", "Xperf", Wpt + "xperf.exe", "prompt", 0xE756, "A command prompt in the folder of xperf, wpr and wpaexporter", true),
		("env", "Deployment prompt", "Deploy", Deploy + "DandISetEnv.bat", "env", 0xE756, "The Deployment and Imaging Tools Environment: DISM, oscdimg, copype", true), ("wsim", "System Image Manager", "WSIM", Deploy + @"WSIM\imgmgr.exe", "", 0xE7B8, "Answer files for setup (Windows SIM)", true),
		("dism", "DISM", "DISM", Deploy + @"*\DISM\dism.exe", "help", 0xE74C, "Images and features of Windows, in a command prompt", true), ("wac", "Assessment Console", "WAC", Adk + @"Windows Assessment Toolkit\*\wac.exe", "", 0xE9F9, "Measures of start, battery and more (WAC)", true),
		("windbg", "WinDbg", "WinDbg", @"Debuggers\*\windbg.exe", "", 0xEBE8, "The debugger of the kits", false), ("xa", "Media eXperience Analyzer", "MXA", @"Media eXperience Analyzer\XA.exe", "", 0xE8B2, "Sound and picture, from a recording", false),
		("icd", "Configuration Designer", "ICD", Adk + @"Imaging and Configuration Designer\x86\ICD.exe", "", 0xE713, "Packages that set up a PC", false), ("vamt", "Volume Activation", "VAMT", Adk + @"VAMT3\Vamt.exe", "", 0xE8D7, "Activation of many PCs (VAMT)", false)
	};

	private static string Processor => RuntimeInformation.OSArchitecture switch { Architecture.Arm64 => "arm64", Architecture.X64 => "amd64", _ => "x86" };

	internal static Dictionary<string, string>? Find()
	{
		string? root = Root();
		if (root == null)
		{
			return null;
		}
		Dictionary<string, string> found = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach ((string id, _, _, string at, _, _, _, _) in All)
		{
			foreach (string path in at.Contains('*') ? new[] { id == "windbg" && Processor == "amd64" ? "x64" : Processor, "x86" }.Select(p => root + at.Replace("*", p)) : new[] { root + at })
			{
				if (File.Exists(path))
				{
					found[id] = path;
					break;
				}
			}
		}
		return found;
	}
}

// A recording of Windows by its own recorder, wpr.exe, which is in every Windows 10 and 11. The launcher only gives it its orders:
// wpr -start <profile>[.light] [-filemode], wpr -stop <file>, wpr -cancel ("WPR command-line options"). It needs administrator
// rights; Windows asks for them where that is set. One recording at a time, so it belongs to no single card.
internal sealed record WprState(WprStep Step, string Profile = "", bool Light = false, bool File = false, DateTime? Since = null, string Word = "", bool Bad = false, string? Saved = null);

internal enum WprStep
{
	Idle, Starting, Recording, Saving, Leaving
}

internal static class Wpr
{
	// The profiles of "wpr -profiles" that say something to people who tune Windows, with what Windows calls them. (Not Heap: it
	// records nothing before the program has been registered for it.)
	internal static readonly (string Id, string Name)[] Profiles =
	{
		("GeneralProfile", "First level triage"), ("CPU", "CPU usage"), ("DiskIO", "Disk I/O activity"), ("FileIO", "File I/O activity"), ("Registry", "Registry I/O activity"), ("Network", "Networking I/O activity"), ("GPU", "GPU activity"), ("DesktopComposition", "Desktop composition activity"),
		("Power", "Power usage"), ("Thermal", "Thermal status"), ("ResidentSet", "Resident Set analysis"), ("VirtualAllocation", "VirtualAlloc usage"), ("Pool", "Pool usage"), ("Handle", "Handle usage"), ("Minifilter", "Minifilter I/O activity"), ("Audio", "Audio glitches"), ("Video", "Video glitches"), ("DotNET", ".NET activity")
	};

	// These have no light variant (wpr -profiledetails says so).
	internal static bool OnlyVerbose(string profile) => profile is "ResidentSet" or "DotNET";

	internal static string NameOf(string profile) => Profiles.FirstOrDefault(p => p.Id == profile).Name ?? profile;

	// (what the program answers, from the texts in windowsperformancerecordercontrol.dll; 1223 and 0x800704C7: no was said to Windows' question)
	internal const int None = unchecked((int)0xC5583000), Already = unchecked((int)0xC5583001), Denied = unchecked((int)0x80070005), Refused = 1223;

	internal static WprState State { get; private set; } = Before();

	internal static event Action? Changed;

	// In place of the real program, for the tests: gets the order, gives the answer.
	internal static Func<string, Task<int>>? Fake;

	internal static string Exe => Path.Combine(Environment.SystemDirectory, "wpr.exe");

	internal static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "WPR Files");   // (where WPRUI puts them)

	internal static string StartOrder(string profile, bool light, bool file) => "-start " + profile + (light && !OnlyVerbose(profile) ? ".light" : ".verbose") + (file ? " -filemode" : "");

	internal static string FileName(string profile, DateTime at) => profile + " " + at.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture) + ".etl";

	// A recording goes on when the launcher starts again, but not when Windows does.
	private static WprState Before()
	{
		WprState? s = SettingsStore.ReadOnlyDiagnostics ? null : Of(AppsKept.Get("widgets.wpr"));
		return s?.Since is DateTime t && t > DateTime.Now.AddMilliseconds(-Environment.TickCount64) ? s : new WprState(WprStep.Idle);
	}

	internal static string Line(WprState s) => string.Join("|", s.Profile, s.Light ? "1" : "0", s.File ? "1" : "0", (s.Since ?? DateTime.MinValue).Ticks.ToString(CultureInfo.InvariantCulture));

	internal static WprState? Of(string? line)
	{
		string[] p = (line ?? "").Split('|');
		return p.Length == 4 && long.TryParse(p[3], NumberStyles.None, CultureInfo.InvariantCulture, out long t) && t > 0 && t < DateTime.MaxValue.Ticks ? new WprState(WprStep.Recording, p[0], p[1] == "1", p[2] == "1", new DateTime(t)) : null;
	}

	private static void Put(WprState s)
	{
		State = s;
		if (!SettingsStore.ReadOnlyDiagnostics)
		{
			AppsKept.Set("widgets.wpr", s.Step is WprStep.Recording or WprStep.Saving or WprStep.Leaving ? Line(s) : null);
		}
		Changed?.Invoke();
	}

	internal static string Said(int code) => code switch
	{
		None => "There is no recording any more",
		Already => "Another recording runs already",
		Denied => "This needs administrator rights",
		Refused or unchecked((int)0x800704C7) => "Not started: Windows was told no",
		_ => "The recorder said no (0x" + code.ToString("X8", CultureInfo.InvariantCulture) + ")"
	};

	// All of these on the thread of the windows.
	internal static async Task Begin(string profile, bool light, bool file)
	{
		if (State.Step != WprStep.Idle)
		{
			return;
		}
		Put(new WprState(WprStep.Starting, profile, light, file));
		int e = await Order(StartOrder(profile, light, file));
		Put(e switch
		{
			0 => new WprState(WprStep.Recording, profile, light, file, DateTime.Now),
			// (somebody else has begun one: it can be saved or thrown away here as well, but since when it runs is not known)
			Already => new WprState(WprStep.Recording, "", Word: Said(e)),
			_ => new WprState(WprStep.Idle, Word: Said(e), Bad: true)
		});
	}

	internal static async Task End(bool save)
	{
		if (State is not { Step: WprStep.Recording } s)
		{
			return;
		}
		Put(s with { Step = save ? WprStep.Saving : WprStep.Leaving, Word = "" });
		string path = Path.Combine(Folder, FileName(s.Profile.Length > 0 ? s.Profile : "Recording", DateTime.Now));
		int e;
		try
		{
			if (save && Fake == null)
			{
				Directory.CreateDirectory(Folder);
			}
			e = await Order(save ? "-stop \"" + path + "\"" : "-cancel");
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Put(s with { Word = "No folder for it: " + ex.Message, Bad = true });
			return;
		}
		Put(e == 0 ? new WprState(WprStep.Idle, Word: save ? "Saved: " + Path.GetFileName(path) : "Thrown away", Saved: save ? path : null)
			: e == None ? new WprState(WprStep.Idle, Word: Said(e), Bad: true) : s with { Word = Said(e), Bad = true });
	}

	private static Task<int> Order(string order) => Fake is { } fake ? fake(order) : Task.Run(async delegate
	{
		try
		{
			// (without a window of its own; where the launcher has no administrator rights Windows asks for them)
			ProcessStartInfo i = InteractiveProcessLauncher.Elevated
				? new ProcessStartInfo(Exe, order) { UseShellExecute = false, CreateNoWindow = true }
				: new ProcessStartInfo(Exe, order) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
			using Process? p = Process.Start(i);
			if (p == null)
			{
				return -1;
			}
			await p.WaitForExitAsync().ConfigureAwait(false);
			Logger.Log("Widgets: wpr " + order.Split(' ')[0] + ": 0x" + p.ExitCode.ToString("X8", CultureInfo.InvariantCulture));
			return p.ExitCode;
		}
		catch (Win32Exception ex)
		{
			Logger.Log("Widgets: wpr: " + ex.Message);
			return ex.NativeErrorCode;
		}
		catch (InvalidOperationException ex)
		{
			Logger.Log("Widgets: wpr: " + ex.Message);
			return -1;
		}
	});
}

internal sealed class AdkView : ToolsView
{
	private sealed class Known
	{
		internal Dictionary<string, string>? At;

		internal bool Read;

		internal long Asked;
	}

	// (the Dism of Windows itself is always there)
	private static string OwnDism => Path.Combine(Environment.SystemDirectory, "Dism.exe");

	protected override List<TechTool>? Tools()
	{
		Known k = State<Known>();
		Dictionary<string, string>? at = Made ? Pretend == "none" ? null : Kits.All.Where(t => t.Usual && t.Id is not ("env" or "wsim") || t.Id == "windbg").ToDictionary(t => t.Id, t => @"C:\Kits\" + t.Id + ".exe") : k.At;
		if (!Made && !k.Read)
		{
			return null;
		}
		if (at is not { Count: > 0 })
		{
			return new List<TechTool>();
		}
		return Kits.All.Where(t => t.Usual || at.ContainsKey(t.Id)).OrderBy(t => at.ContainsKey(t.Id) || t.Id == "dism" ? 0 : 1).Select(delegate((string Id, string Name, string Short, string At, string How, int Glyph, string Does, bool Usual) t)
		{
			bool there = at.TryGetValue(t.Id, out string? path);
			if (!there && t.Id == "dism")
			{
				(there, path) = (true, OwnDism);
			}
			if (!there)
			{
				return new TechTool(t.Id, t.Name, t.Short, t.Glyph, null, t.Name + " is not on this PC.\n" + t.Does + ".\nClick to open Microsoft's page where it can be had.", _ => WidgetFeeds.Open(Kits.Page), false);
			}
			string file = path!, folder = Path.GetDirectoryName(file)!;
			return new TechTool(t.Id, t.Name, t.Short, t.Glyph, t.How.Length == 0 ? file : null, t.Name + "\n" + t.Does + ".\n" + file + (Admin ? "\nClick to start it as administrator." : "\nCtrl and a click: as administrator."), delegate(bool admin)
			{
				switch (t.How)
				{
				case "prompt": Start(Prompt, "/k cd /d \"" + folder + "\" & title " + t.Name, admin, folder); break;
				case "env": Start(Prompt, "/k \"\"" + file + "\"\"", admin, folder); break;
				case "help": Start(Prompt, "/k \"\"" + file + "\" /?\"", admin, folder); break;
				default: Start(file, "", admin); break;
				}
			});
		}).ToList();
	}

	protected override FrameworkElement None() => Offer(0xE90F, Size == "S" ? "No Windows ADK here" : "The Windows ADK is not on this PC", ("Get it", delegate { WidgetFeeds.Open(Kits.Page); }));

	protected override void Ask()
	{
		Known k = State<Known>();
		if (k.Read && Environment.TickCount64 - k.Asked < 600000)
		{
			return;
		}
		k.Asked = Environment.TickCount64;
		Read(Kits.Find, delegate(Dictionary<string, string>? at)
		{
			(k.At, k.Read) = (at, true);
			Show();
		});
	}

	// (once a second while it records, and only while the card can be seen)
	protected override long Again(long now)
	{
		WprState s = Wpr.State;
		return s is { Step: WprStep.Recording, Since: DateTime t } ? now + 1000 - (long)(DateTime.Now - t).TotalMilliseconds % 1000 + 15 : now + (State<Known>().Read ? 600000 : 1500);
	}

	// ----- the recorder under the tools

	private TextBlock? _time;

	private bool Light => Item.Get("light") == "1" && !Wpr.OnlyVerbose(Profile);

	private bool ToFile => Item.Get("file") == "1";

	private string Profile => Item.Get("profile") is string p && Wpr.Profiles.Any(x => x.Id == p) ? p : "GeneralProfile";

	private WprState Recorder => !Made ? Wpr.State : Pretend switch
	{
		"recording" => new WprState(WprStep.Recording, "CPU", false, false, MadeNow.AddSeconds(-125.0)),
		"saving" => new WprState(WprStep.Saving, "CPU", false, false, MadeNow.AddSeconds(-125.0)),
		"saved" => new WprState(WprStep.Idle, Word: "Saved: " + Wpr.FileName("CPU", MadeNow), Saved: @"C:\CPU.etl"),
		"error" => new WprState(WprStep.Idle, Word: Wpr.Said(Wpr.Denied), Bad: true),
		_ => new WprState(WprStep.Idle)
	};

	protected override int Most => Size == "L" ? 12 : 4;

	protected override int Usual => Size == "L" ? 8 : 4;

	protected override double Foot => Size == "S" ? 0.0 : Size == "L" ? 52.0 : 42.0;

	protected override string StripKey => Recorder + "|" + Profile + Light + ToFile;

	internal static string Lasted(TimeSpan t) => t.TotalHours >= 1.0 ? (int)t.TotalHours + t.ToString(@"\:mm\:ss", CultureInfo.InvariantCulture) : (int)t.TotalMinutes + t.ToString(@"\:ss", CultureInfo.InvariantCulture);

	private string Lasted(WprState s) => s.Since is DateTime t ? "Recording " + Lasted(Now - t) : "Recording";

	private static string How(bool light, bool file) => (light ? "Light" : "Verbose") + (file ? ", to a file" : ", in memory");

	protected override void Show()
	{
		WprState s = Recorder;
		Beside(s.Step == WprStep.Recording && Size == "S" ? Lasted(s).Replace("Recording ", "") : "");
		if (_time != null && s.Step == WprStep.Recording)
		{
			_time.Text = Lasted(s);
			return;   // (only its time goes on)
		}
		base.Show();
	}

	protected override FrameworkElement? Strip()
	{
		WprState s = Recorder;
		_time = null;
		DockPanel d = new DockPanel { VerticalAlignment = VerticalAlignment.Bottom, Height = 34.0 };
		StackPanel keys = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
		void Key(FrameworkElement k, double wide = 0.0)
		{
			k.Height = 30.0;
			if (wide > 0.0)
			{
				k.Width = wide;
			}
			keys.Children.Add(Put(k, keys.Children.Count == 0 ? 8.0 : 6.0));
		}
		string what = Wpr.NameOf(s.Step == WprStep.Idle ? Profile : s.Profile.Length > 0 ? s.Profile : "Begun by another program");
		string one, two;
		switch (s.Step)
		{
		case WprStep.Recording:
			one = Lasted(s);
			two = s.Word.Length > 0 ? s.Word : Size == "M" ? what : what + Mid + How(s.Light, s.File);
			Key(Chip(0xE71A, "Stop", "Stop the recording and save it", delegate { Do(() => Wpr.End(true)); }), 78.0);
			Key(Round(0xE74D, 30.0, "Throw the recording away", Leave, 13.0));
			break;
		case WprStep.Starting:
			(one, two) = ("Starting\u2026", what);
			break;
		case WprStep.Saving:
			(one, two) = ("Saving the recording\u2026", "This can take some minutes");
			break;
		case WprStep.Leaving:
			(one, two) = ("Throwing it away\u2026", what);
			break;
		default:
			one = what;
			two = s.Word.Length > 0 ? s.Word : How(Light, ToFile);
			if (s.Saved is string saved)
			{
				Key(Round(0xE8E5, 30.0, "Open the recording: " + Path.GetFileName(saved), delegate { OpenRecording(saved); }, 13.0));
			}
			Key(Chip(0xE7C8, "Record", "Record: " + what + ", " + How(Light, ToFile).ToLowerInvariant(), delegate { Do(() => Wpr.Begin(Profile, Light, ToFile)); }), 88.0);
			break;
		}
		d.Children.Add(To(keys, Dock.Right));
		TextBlock first = Even(Text(one, Tone.Normal, weight: Strong));
		StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { first, Text(two, Tone.Small, s.Bad ? Tone.Hot : Tone.Ink2) } };
		if (s.Step == WprStep.Recording)
		{
			_time = first;
			DockPanel red = new DockPanel();
			red.Children.Add(To(Put(Glyph(0xE7C8, 13.0, Tone.Hot), 0.0, 0.0, 8.0), Dock.Left));
			red.Children.Add(words);
			red.ToolTip = "Windows is being recorded" + (s.Since is DateTime t ? " since " + Long(t) : "") + ".\n" + what + (s.Profile.Length > 0 ? Mid + How(s.Light, s.File) : "");
			d.Children.Add(red);
		}
		else
		{
			FrameworkElement p = Press(Put(words, 6.0, 0.0, 6.0), "Recording of Windows: " + one + ", " + two, delegate { TaskbarWindow.OpenMenu(Choice()); }, tip: false);
			p.ToolTip = "A recording of Windows with WPR, for Performance Analyzer.\n" + what + Mid + How(Light, ToFile) + "\nClick to choose what is recorded." + (s.Word.Length > 0 ? "\n\n" + s.Word : "");
			d.Children.Add(Put(p, -6.0));
		}
		return new Border { BorderBrush = Tone.Line, BorderThickness = new Thickness(0.0, 1.0, 0.0, 0.0), Child = d };
	}

	private void Do(Func<Task> what)
	{
		if (!Made)
		{
			_ = what();
		}
	}

	private void Leave()
	{
		if (!Made && AskWindow.Ask("Throw the recording away", "What has been recorded until now is lost.", "Throw away"))
		{
			_ = Wpr.End(false);
		}
	}

	private void OpenRecording(string file)
	{
		string? wpa = State<Known>().At?.GetValueOrDefault("wpa");
		if (Made)
		{
			return;
		}
		if (wpa != null)
		{
			Start(wpa, "\"" + file + "\"", false);
		}
		else
		{
			Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + file + "\"", false);
		}
	}

	private object[] ProfileRows() => Wpr.Profiles.Select(p => (object)TaskbarContextMenu.Choice(p.Name, p.Id == Profile, delegate { Keep("profile", p.Id == "GeneralProfile" ? null : p.Id); })).ToArray();

	private void HowRows(ItemCollection to)
	{
		to.Add(TaskbarContextMenu.Choice("Verbose", !Light, delegate { Keep("light", null); }));
		to.Add(TaskbarContextMenu.Choice("Light", Light, delegate { Keep("light", "1"); }));
		to.Add(TaskbarContextMenu.Sep());
		to.Add(TaskbarContextMenu.Choice("In memory: the last part is kept", !ToFile, delegate { Keep("file", null); }));
		to.Add(TaskbarContextMenu.Choice("To a file: grows until you stop", ToFile, delegate { Keep("file", "1"); }));
	}

	private void Keep(string name, string? value)
	{
		Item.Set.Remove(name);
		if (value != null)
		{
			Item.Set[name] = value;
		}
		Chosen();
	}

	private ContextMenu Choice()
	{
		ContextMenu m = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"], Placement = PlacementMode.MousePoint, PlacementTarget = Host };
		TaskbarContextMenu.ApplyTheme(m);
		m.Items.Add(TaskbarContextMenu.Caption("What is recorded"));
		foreach (object row in ProfileRows())
		{
			m.Items.Add(row);
		}
		m.Items.Add(TaskbarContextMenu.Sep());
		HowRows(m.Items);
		return m;
	}

	internal override FrameworkElement Build()
	{
		if (!Made)
		{
			Wpr.Changed += Anew;
		}
		_time = null;
		return base.Build();
	}

	internal override void Dispose()
	{
		Wpr.Changed -= Anew;
		base.Dispose();
	}

	private void Anew()
	{
		_time = null;
		Show();
		Owner?.Soon();
	}

	internal override void Menu(ContextMenu m)
	{
		Choices(m, Tools());
		m.Items.Add(AdminRow());
		m.Items.Add(TaskbarContextMenu.Sub("Record", 0xE7C8, ProfileRows()));
		MenuItem how = TaskbarContextMenu.Sub("How it records", 0xE713);
		HowRows(how.Items);
		m.Items.Add(how);
		m.Items.Add(TaskbarContextMenu.Leaf("Folder of the recordings", 0xE8B7, delegate { Open(Directory.Exists(Wpr.Folder) ? Wpr.Folder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)); }));
		m.Items.Add(TaskbarContextMenu.Leaf("The kits on the web", 0xE774, delegate { WidgetFeeds.Open(Kits.Page); }));
	}
}

// ----- consoles of Windows

internal sealed class ConsolesView : ToolsView
{
	// Id, name, file in System32, what follows it, sign, what it does. Where the launcher has a window of its own for one and the user
	// has chosen it, that one opens (OwnWindows, OwnApps).
	internal static readonly (string Id, string Name, string Short, string File, string Args, int Glyph, string Does)[] All =
	{
		("eventvwr", "Event Viewer", "Events", "eventvwr.msc", "", 0xE7BA, "What Windows and programs have written down"), ("devmgmt", "Device Manager", "Devices", "devmgmt.msc", "", 0xE772, "Devices and their drivers"), ("diskmgmt", "Disk Management", "Disks", "diskmgmt.msc", "", 0xEDA2, "Disks, partitions and letters"), ("services", "Services", "Services", "services.msc", "", 0xE9F5, "Programs that run for Windows"),
		("perfmon", "Performance Monitor", "Perfmon", "perfmon.msc", "", 0xE9D9, "Counters of everything, as curves"), ("resmon", "Resource Monitor", "Resmon", "resmon.exe", "", 0xE9D2, "Who uses processor, memory, disk and network"), ("taskschd", "Task Scheduler", "Tasks", "taskschd.msc", "", 0xE787, "What runs at a time or after something"), ("regedit", "Registry", "Registry", @"..\regedit.exe", "", 0xE74C, "Windows' settings, key by key"),
		("gpedit", "Group Policy", "Policies", "gpedit.msc", "", 0xE8D7, "The policies of this PC"), ("compmgmt", "Computer Management", "Computer", "compmgmt.msc", "", 0xE90F, "Many of these in one window"), ("msinfo32", "System Information", "System info", "msinfo32.exe", "", 0xE946, "Everything about this PC"), ("msconfig", "System Configuration", "Msconfig", "msconfig.exe", "", 0xE713, "Start and boot"),
		("wf", "Firewall", "Firewall", "wf.msc", "", 0xE83D, "Rules for what may come in and go out"), ("ncpa", "Network Connections", "Adapters", "ncpa.cpl", "", 0xE839, "Adapters and their settings"), ("certlm", "Certificates", "Certificates", "certlm.msc", "", 0xEB95, "Certificates of this PC"), ("lusrmgr", "Users and Groups", "Users", "lusrmgr.msc", "", 0xE716, "Local accounts"),
		("secpol", "Security Policy", "Security", "secpol.msc", "", 0xE72E, "Passwords, rights and audit"), ("fsmgmt", "Shared Folders", "Shares", "fsmgmt.msc", "", 0xE72D, "Shares, and who has them open"), ("powercfg", "Power Options", "Power", "powercfg.cpl", "", 0xE945, "Power plans"), ("env", "Environment Variables", "Variables", "rundll32.exe", "sysdm.cpl,EditEnvironmentVariables", 0xE8FD, "PATH and the others"),
		("sysdm", "Advanced System", "Advanced", "SystemPropertiesAdvanced.exe", "", 0xE7F8, "Visual effects, start and recovery, paging file"), ("features", "Windows Features", "Features", "OptionalFeatures.exe", "", 0xE74C, "Parts of Windows, on and off"), ("dxdiag", "DirectX Diagnostic", "DxDiag", "dxdiag.exe", "", 0xE7FC, "Graphics and sound"), ("mdsched", "Memory Diagnostic", "Memory", "MdSched.exe", "", 0xE950, "Tests the memory at the next start"),
		("printmgmt", "Print Management", "Printers", "printmanagement.msc", "", 0xE749, "Printers, drivers and ports"), ("virtmgmt", "Hyper-V Manager", "Hyper-V", "virtmgmt.msc", "", 0xE977, "Virtual machines"), ("tpm", "TPM", "TPM", "tpm.msc", "", 0xE8D7, "The security chip"), ("odbc", "ODBC", "ODBC", "odbcad32.exe", "", 0xE968, "Data sources")
	};

	private static HashSet<string>? _there;

	private static bool _asking;

	protected override List<TechTool>? Tools()
	{
		HashSet<string>? there = Made ? All.Select(a => a.Id).ToHashSet() : _there;
		return there == null ? null : All.Where(a => there.Contains(a.Id)).Select(a => new TechTool(a.Id, a.Name, a.Short, a.Glyph, PictureOf(a.File), a.Name + "\n" + a.Does + "." + (Admin ? "\nClick to start it as administrator." : "\nCtrl and a click: as administrator."), delegate(bool admin)
		{
			// (by its bare name, so that the launcher's own window can take its place)
			Open(Path.GetFileName(a.File), a.Args.Length > 0 ? a.Args : null, admin);
		})).ToList();
	}

	private static string PictureOf(string file) => Path.GetFullPath(Path.Combine(Environment.SystemDirectory, file == "rundll32.exe" ? "SystemPropertiesAdvanced.exe" : file));

	protected override FrameworkElement None() => Empty(0xE90F, "No tools chosen");

	protected override void Ask()
	{
		if (_there != null || _asking)
		{
			return;
		}
		_asking = true;
		// (Windows Home has no policies, and Hyper-V is there only when it is turned on)
		Read(() => All.Where(a => File.Exists(Path.Combine(Environment.SystemDirectory, a.File))).Select(a => a.Id).ToHashSet(), delegate(HashSet<string> there)
		{
			(_there, _asking) = (there, false);
			Show();
		});
	}

	protected override long Again(long now) => _there == null ? now + 1000 : long.MaxValue;

	internal override void Menu(ContextMenu m)
	{
		Choices(m, Tools());
		m.Items.Add(AdminRow());
	}
}
