#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

// ===== network: what this PC's way out is, and how long the hosts of the user's choice take to answer

internal sealed class NetFacts
{
	internal string Name = "", What = "", Device = "", Mac = "";

	// Bits a second, as the adapter says it; 0: it does not say.
	internal long Speed;

	internal int Mtu;

	internal bool? Dhcp;

	internal List<string> Four = new List<string>(), Six = new List<string>(), Routers = new List<string>(), Dns = new List<string>();

	internal string Address => Four.Count > 0 ? Four[0] : Six.Count > 0 ? Six[0] : "";

	internal string Router => Routers.Count > 0 ? Routers[0] : "";

	// Which way out it is: another adapter, router or address is another one.
	internal string Way => Name + "|" + Router + "|" + Address;

	// In place of Windows, for the tests.
	internal static Func<NetFacts?>? Fake;

	internal static string SpeedWord(long bits) => bits <= 0 ? "Not known" : bits >= 1000000000L ? TechView.N(bits / 1e9, "0.##") + " Gbps" : TechView.N(bits / 1e6, "0.#") + " Mbps";

	// The adapter Windows would send through to reach the internet (GetBestInterfaceEx asks the routing table, nothing is sent), and
	// what Windows says about it (GetAdaptersAddresses). Null: no adapter is connected.
	internal static NetFacts? Read()
	{
		if (Fake is { } fake)
		{
			return fake();
		}
		int best = Best(new byte[] { 2, 0, 0, 0, 8, 8, 8, 8, 0, 0, 0, 0, 0, 0, 0, 0 });
		bool six = best < 0;
		if (six)
		{
			byte[] to = new byte[28];
			to[0] = 23;
			IPAddress.Parse("2001:4860:4860::8888").GetAddressBytes().CopyTo(to, 8);
			best = Best(to);
		}
		NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback).ToArray();
		NetworkInterface? n = all.FirstOrDefault(x => IndexOf(x, six) == best) ?? all.FirstOrDefault(x => x.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 && x.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal)));
		if (n == null)
		{
			return null;
		}
		IPInterfaceProperties p = n.GetIPProperties();
		NetFacts f = new NetFacts
		{
			Name = n.Name, Device = n.Description, Speed = Math.Max(0L, n.Speed),
			What = n.NetworkInterfaceType switch { NetworkInterfaceType.Wireless80211 => "Wi-Fi", NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel or (NetworkInterfaceType)53 => "VPN", NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2 => "Mobile", _ => "Ethernet" },
			Mac = string.Join("-", n.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2", CultureInfo.InvariantCulture)))
		};
		foreach (UnicastIPAddressInformation a in p.UnicastAddresses)
		{
			if (a.Address.AddressFamily == AddressFamily.InterNetwork)
			{
				f.Four.Add(a.Address + "/" + a.PrefixLength);
			}
			else if (a.Address.AddressFamily == AddressFamily.InterNetworkV6 && !a.Address.IsIPv6LinkLocal && a.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred)
			{
				f.Six.Add(a.Address.ToString());
			}
		}
		f.Routers.AddRange(p.GatewayAddresses.Select(g => g.Address).Where(g => !g.Equals(IPAddress.Any) && !g.Equals(IPAddress.IPv6Any)).OrderBy(g => g.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).Select(g => g.ToString()));
		f.Dns.AddRange(p.DnsAddresses.Where(d => !d.IsIPv6SiteLocal).OrderBy(d => d.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).Select(d => d.ToString()));
		try
		{
			IPv4InterfaceProperties four = p.GetIPv4Properties();
			(f.Mtu, f.Dhcp) = (four.Mtu, four.IsDhcpEnabled);
		}
		catch (NetworkInformationException)   // an adapter without IPv4
		{
		}
		return f;
	}

	private static int IndexOf(NetworkInterface n, bool six)
	{
		try
		{
			return six ? n.GetIPProperties().GetIPv6Properties().Index : n.GetIPProperties().GetIPv4Properties().Index;
		}
		catch (NetworkInformationException)
		{
			return -2;
		}
	}

	private static int Best(byte[] to) => GetBestInterfaceEx(to, out uint index) == 0u ? (int)index : -1;

	[DllImport("iphlpapi.dll")] private static extern uint GetBestInterfaceEx(byte[] to, out uint index);

	internal static NetFacts MadeUp() => new NetFacts { Name = "Ethernet", What = "Ethernet", Device = "Contoso 2.5G Adapter", Mac = "02-00-5E-10-00-01", Speed = 2500000000L, Mtu = 1500, Dhcp = true, Four = { "192.168.1.24/24" }, Six = { "2001:db8:2f:10::24" }, Routers = { "192.168.1.1" }, Dns = { "192.168.1.1", "1.1.1.1" } };
}

// The last answers of one host. -1: none came.
internal sealed class PingLog
{
	internal const int Most = 60;

	private readonly List<int> _last = new List<int>();

	// Why there is no answer at all: the name is not known.
	internal string Trouble = "";

	internal IReadOnlyList<int> Last => _last;

	internal void Add(int ms)
	{
		if (_last.Count == Most)
		{
			_last.RemoveAt(0);
		}
		_last.Add(ms);
	}

	internal string Word => Trouble.Length > 0 ? Trouble : _last.Count == 0 ? "\u2026" : Ms(_last[^1]);

	// (Windows gives whole milliseconds)
	internal static string Ms(int ms) => ms < 0 ? "No answer" : ms == 0 ? "< 1 ms" : ms + " ms";

	internal double? Average => _last.Any(v => v >= 0) ? _last.Where(v => v >= 0).Average() : null;

	// The mean difference between one answer and the next one.
	internal double? Jitter
	{
		get
		{
			int[] v = _last.Where(x => x >= 0).ToArray();
			return v.Length < 2 ? null : Enumerable.Range(1, v.Length - 1).Average(i => (double)Math.Abs(v[i] - v[i - 1]));
		}
	}

	internal double Lost => _last.Count == 0 ? 0.0 : 100.0 * _last.Count(v => v < 0) / _last.Count;

	internal string Facts => _last.Count < 2 ? "" : Average is double a ? "average " + TechView.N(a) + TechView.Mid + "jitter " + TechView.N(Jitter ?? 0.0) + TechView.Mid + "lost " + TechView.N(Lost) + " %" : "none of " + _last.Count + " answered";
}

// A line of answers. One that did not come leaves a gap with a bar in it.
internal sealed class PingLine : WidgetPart
{
	internal IReadOnlyList<int> Last = Array.Empty<int>();

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight;
		if (w < 8.0 || h < 6.0)
		{
			return;
		}
		dc.DrawLine(WidgetTone.Stroke(Tone.Line, 1.0), new Point(0.0, h - 0.5), new Point(w, h - 0.5));
		double most = Math.Max(8.0, (Last.Count == 0 ? 0 : Last.Max()) * 1.15), step = w / (PingLog.Most - 1);
		int from = PingLog.Most - Last.Count;
		Pen line = WidgetTone.Stroke(Tone.Sign, 1.6, true);
		StreamGeometry g = new StreamGeometry();
		using (StreamGeometryContext s = g.Open())
		{
			bool open = false;
			for (int i = 0; i < Last.Count; i++)
			{
				if (Last[i] < 0)
				{
					open = false;
					continue;
				}
				Point at = new Point((from + i) * step, h - 2.0 - Last[i] / most * (h - 4.0));
				if (!open)
				{
					s.BeginFigure(at, false, false);
					// (one answer alone between two that did not come is still a point)
					s.LineTo(new Point(at.X + 0.1, at.Y), true, true);
				}
				else
				{
					s.LineTo(at, true, true);
				}
				open = true;
			}
		}
		g.Freeze();
		dc.DrawGeometry(null, line, g);
		for (int i = 0; i < Last.Count; i++)
		{
			if (Last[i] < 0)
			{
				dc.DrawRectangle(Tone.Hot, null, new Rect(Math.Min(w - 2.0, (from + i) * step - 1.0), 1.0, 2.0, h - 2.0));
			}
		}
	}
}

internal sealed class NetworkView : TechView
{
	internal const string Router = "router";

	// So long a public address stands there after it was asked for, in milliseconds.
	internal static int Lasts = 600000;

	private static NetFacts? _facts;

	private static bool _read;

	private static long _asked;

	private static readonly Dictionary<string, PingLog> Logs = new Dictionary<string, PingLog>(StringComparer.OrdinalIgnoreCase);

	// The public address, the way out it was asked through, and when.
	private sealed class Known
	{
		internal string Public = "", For = "";

		internal int Networks;

		internal long Asked;

		internal DateTime At;

		internal bool Asking;

		// Ten minutes at most, and only as long as no address of this PC changes: behind a VPN it is another one.
		internal bool Holds(NetFacts f) => Public.Length > 0 && For == f.Way && Networks == NetInfo.Networks && Environment.TickCount64 - Asked < Lasts;
	}

	// In place of a ping, for the tests.
	internal static Func<string, Task<(string, int, string)>>? Fake;

	private readonly List<(string Host, PingLine Line, TextBlock Word, TextBlock? Facts)> _rows = new List<(string, PingLine, TextBlock, TextBlock?)>();

	// One host on each line.
	internal static List<string> Hosts(string? kept) => kept == null ? new List<string> { Router, "8.8.8.8" } : kept.Split('\n').Where(h => h == Router || Fits(h)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

	internal static bool Fits(string host) => host.Length is > 0 and < 254 && Uri.CheckHostName(host) != UriHostNameType.Unknown;

	internal List<string> Mine => Hosts(Own("hosts"));

	internal override FrameworkElement Build()
	{
		_rows.Clear();
		return base.Build();
	}

	protected override void Show()
	{
		NetFacts? f = Made ? Pretend == "none" ? null : NetFacts.MadeUp() : _facts;
		if (f == null)
		{
			if (Made || _read)
			{
				Beside("");
				Fill("none", () => Empty(0xF384, "No network", Size == "S" ? "" : "No adapter of this PC is connected."));
			}
			return;
		}
		Known k = State<Known>();
		if (Made && Pretend == "public")
		{
			(k.Public, k.For, k.Networks, k.Asked, k.At) = ("203.0.113.7", f.Way, NetInfo.Networks, Environment.TickCount64, MadeNow);
		}
		string open = k.Holds(f) ? k.Public : "";
		string key = string.Join("|", f.Name, f.Address, f.Router, string.Join(",", f.Dns), string.Join(",", f.Six), f.Speed, open, k.At.Ticks, k.Asking, string.Join(",", Mine));
		Fill(key, delegate
		{
			_rows.Clear();
			return Size == "S" ? Small(f) : Size == "M" ? Medium(f) : Large(f, open, k.At, k.Asking);
		});
		Pings();
	}

	private PingLog LogOf(string host)
	{
		if (Made)
		{
			return MadeUp(host, Pretend);
		}
		string real = host == Router ? _facts?.Router ?? "" : host;
		return Logs.TryGetValue(real, out PingLog? l) ? l : Logs[real] = new PingLog();
	}

	internal static PingLog MadeUp(string host, string state)
	{
		PingLog l = new PingLog();
		int seed = host.Sum(c => c);
		if (state == "error" && host != Router)
		{
			l.Trouble = "Name not found";
			return l;
		}
		for (int i = 0; i < PingLog.Most; i++)
		{
			seed = (seed * 1103515245 + 12345) & 0x7FFFFFFF;
			int noise = seed >> 16;
			l.Add(state == "lost" && i % 17 is 11 or 12 ? -1 : host == Router ? noise % 9 == 0 ? 2 : noise % 3 == 0 ? 1 : 0 : 13 + noise % 4 + (i is 22 or 41 ? 17 : 0));
		}
		return l;
	}

	// Only the lines and the numbers change, nothing is built again.
	private void Pings()
	{
		foreach ((string host, PingLine line, TextBlock word, TextBlock? facts) in _rows)
		{
			PingLog l = LogOf(host);
			line.Last = l.Last;
			line.InvalidateVisual();
			word.Text = l.Word;
			word.Foreground = l.Trouble.Length > 0 || l.Last.Count > 0 && l.Last[^1] < 0 ? Tone.Hot : Tone.Ink;
			if (facts != null)
			{
				facts.Text = l.Facts;
			}
			line.ToolTip = l.Facts.Length > 0 ? "The last " + l.Last.Count + " answers of " + host + ", in milliseconds: " + l.Facts + "." : null;
		}
	}

	protected override void Ask()
	{
		string[] hosts = Size == "S" ? Mine.Where(h => h != Router).Concat(Mine).Take(1).ToArray() : Mine.Take(Size == "L" ? 3 : 2).ToArray();
		bool facts = !_read || Environment.TickCount64 - _asked > 30000;
		NetFacts? had = _facts;
		long asked = _asked;
		Later(async delegate
		{
			NetFacts? f = facts ? NetFacts.Read() : had;
			(string, int, string)[] got = f == null ? Array.Empty<(string, int, string)>() : await Task.WhenAll(hosts.Select(h => h == Router ? f.Router : h).Where(h => h.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Select(Fake ?? One)).ConfigureAwait(false);
			return (f, got);
		}, delegate((NetFacts? F, (string Host, int Ms, string Trouble)[] Got) r)
		{
			// (only what this turn has read itself: while it waited for a router that does not answer, newer facts may have come with the
			// public address, or from another card)
			if (facts && _asked == asked)
			{
				(_facts, _read, _asked) = (r.F, true, Environment.TickCount64);
			}
			foreach ((string host, int ms, string trouble) in r.Got)
			{
				PingLog l = Logs.TryGetValue(host, out PingLog? had2) ? had2 : Logs[host] = new PingLog();
				l.Trouble = trouble;
				if (trouble.Length == 0)
				{
					l.Add(ms);
				}
			}
			Show();
		});
	}

	// One echo request of ICMP (IcmpSendEcho2), and two seconds to answer.
	private static async Task<(string, int, string)> One(string host)
	{
		try
		{
			using Ping p = new Ping();
			PingReply r = await p.SendPingAsync(host, 2000).ConfigureAwait(false);
			return (host, r.Status == IPStatus.Success ? (int)r.RoundtripTime : -1, "");
		}
		catch (PingException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData })
		{
			return (host, -1, "Name not found");
		}
		catch (Exception ex) when (ex is PingException or SocketException or ArgumentException)
		{
			return (host, -1, "");
		}
	}

	// (without a host to ping only the facts are read, every half minute)
	protected override long Again(long now) => now + (!_read ? 1000 : Mine.Count == 0 ? 30500 : 5000);

	// ----- what stands on it

	private static string Bare(string address) => address.Split('/')[0];

	// A host: its name, its last answer, the line of answers, and what they come to.
	private FrameworkElement Answers(string host, double high, bool facts)
	{
		PingLine line = new PingLine { Tone = Tone, Height = high };
		TextBlock word = Even(Text("", Tone.Small + 1.0, weight: Strong)), more = Text("", Tone.Small, Tone.Ink2);
		_rows.Add((host, line, word, facts ? more : null));
		DockPanel top = new DockPanel { Children = { To(Put(word, 8.0), Dock.Right), Text(host == Router ? "Router" : host, Tone.Small + 1.0, Tone.Ink2) } };
		StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { top, Put(line, 0.0, 2.0) } };
		if (facts)
		{
			s.Children.Add(Put(more, 0.0, 3.0));
		}
		return s;
	}

	private FrameworkElement Small(NetFacts f)
	{
		string address = Bare(f.Address);
		StackPanel top = new StackPanel { Children = { Even(Text(address.Length > 0 ? address : "No address", address.Length > 15 ? Tone.Small : Tone.Normal + 1.0, weight: Strong)), Put(Text(f.Name + Mid + NetFacts.SpeedWord(f.Speed), Tone.Small, Tone.Ink2), 0.0, 1.0) } };
		FrameworkElement p = Press(Put(top, 6.0, 2.0, 6.0, 2.0), "Copy the address", delegate { Copy(address); }, tip: false);
		p.ToolTip = f.Device + "\nClick to copy the address.";
		Grid g = new Grid { Children = { Put(p, -6.0, -2.0, -6.0, down: VerticalAlignment.Top) } };
		if ((Mine.FirstOrDefault(h => h != Router) ?? Mine.FirstOrDefault()) is string host)
		{
			g.Children.Add(Put(Answers(host, 24.0, false), down: VerticalAlignment.Bottom));
		}
		return g;
	}

	private FrameworkElement Medium(NetFacts f)
	{
		Grid g = new Grid();
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
		string address = Bare(f.Address), dns = string.Join(", ", f.Dns);
		StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		s.Children.Add(Text(f.Name + Mid + NetFacts.SpeedWord(f.Speed), Tone.Small, Tone.Ink2));
		s.Children.Add(Put(Even(Text(address.Length > 0 ? address : "No address", address.Length > 15 ? Tone.Small + 1.0 : Tone.Large, weight: Strong)), 0.0, 1.0, 0.0, 5.0));
		s.Children.Add(Even(Text("Router " + (f.Router.Length > 0 ? f.Router : "none"), Tone.Small + 1.0, Tone.Ink2)));
		s.Children.Add(Put(Even(Text("DNS " + (dns.Length > 0 ? dns : "none"), Tone.Small + 1.0, Tone.Ink2)), 0.0, 2.0));
		FrameworkElement p = Press(Put(s, 6.0, 0.0, 6.0), "Copy the address", delegate { Copy(address); }, tip: false);
		p.ToolTip = Long(f) + "\nClick to copy the address.";
		g.Children.Add(Put(p, -6.0, 0.0, 4.0));
		string[] hosts = Mine.Take(2).ToArray();
		FrameworkElement lines = Rows(hosts.Select(h => (UIElement)Answers(h, hosts.Length == 1 ? 40.0 : 20.0, false)), Math.Max(1, hosts.Length));
		Grid.SetColumn(lines, 1);
		g.Children.Add(Put(lines, 10.0));
		return g;
	}

	private static string Long(NetFacts f) => f.Device + (f.Mac.Length > 0 ? "\nMAC address " + f.Mac : "") + (f.Mtu > 0 ? "\nMTU " + f.Mtu : "") + (f.Dhcp is bool d ? "\nAddress " + (d ? "by DHCP" : "set by hand") : "");

	private FrameworkElement Large(NetFacts f, string open, DateTime at, bool asking)
	{
		List<UIElement> l = new List<UIElement>
		{
			Line("Address", f.Four.Count > 0 ? f.Four[0] : "None", first: true, tip: Long(f) + (f.Four.Count > 1 ? "\nAll: " + string.Join(", ", f.Four) : ""), copy: Bare(f.Address)),
			Line("IPv6", f.Six.Count > 0 ? f.Six[0] : "None", tip: f.Six.Count > 0 ? string.Join("\n", f.Six) : "No address of IPv6 that reaches beyond this network."),
			Line("Router", f.Router.Length > 0 ? f.Router : "None", tip: f.Routers.Count > 0 ? "Gateway: " + string.Join(", ", f.Routers) : "This network has no way out."),
			Line("DNS", f.Dns.Count > 0 ? string.Join(", ", f.Dns.Take(2)) : "None", tip: f.Dns.Count > 0 ? string.Join("\n", f.Dns) : null, copy: string.Join(", ", f.Dns)),
			Line(f.Name, NetFacts.SpeedWord(f.Speed), tip: Long(f) + "\nThe speed of the link, as the adapter gives it.")
		};
		l.Add(open.Length > 0 ? Line("Public address", open, tip: "Public address: " + open + "\nSeen by api.ipify.org at " + at.ToString("HH:mm", CultureInfo.InvariantCulture) + ". It stands here for ten minutes, or until the network changes.") : Line("Public address", asking ? "Asking\u2026" : "Show", tip: "Asks api.ipify.org under which address this PC is seen on the internet.", ink: Tone.Tiles ? null : Tone.Accent, click: AskPublic, does: "Show the public address"));
		DockPanel all = new DockPanel();
		UIElement facts = Rows(l, 6);
		string[] hosts = Mine.Take(3).ToArray();
		((FrameworkElement)facts).Height = Math.Round(Room.Height * (hosts.Length > 0 ? 0.53 : 0.72));
		all.Children.Add(To((FrameworkElement)facts, Dock.Top));
		if (hosts.Length > 0)
		{
			all.Children.Add(Put(Rows(hosts.Select(h => (UIElement)Answers(h, hosts.Length == 3 ? 16.0 : hosts.Length == 2 ? 20.0 : 50.0, hosts.Length < 3)), hosts.Length), 0.0, 8.0));
		}
		return all;
	}

	// Asked anew each time, never from what the launcher remembers. The facts on the card may be half a minute old, so the way out is looked
	// at before and after the question: an answer that came while it changed belongs to neither.
	internal void AskPublic()
	{
		Known k = State<Known>();
		if (Made || k.Asking || _facts == null)
		{
			return;
		}
		(k.Asking, k.Public) = (true, "");
		Show();
		System.Windows.Threading.Dispatcher ui = Host.Dispatcher;
		Task.Run(async delegate
		{
			int networks = NetInfo.Networks;
			NetFacts? before = NetFacts.Read();
			string? got = await NetInfo.PublicIpAsync(CancellationToken.None, fresh: true).ConfigureAwait(false);
			NetFacts? after = NetFacts.Read();
			return (Facts: after, Got: got, Networks: networks, Same: before != null && before.Way == after?.Way && networks == NetInfo.Networks);
		}).ContinueWith(t => ui.BeginInvoke((Action)delegate
		{
			k.Asking = false;
			bool read = t.Status == TaskStatus.RanToCompletion;
			string? got = read ? t.Result.Got : null;
			if (read)
			{
				(_facts, _asked) = (t.Result.Facts, Environment.TickCount64);
				if (got != null && t.Result.Same)
				{
					(k.Public, k.For, k.Networks, k.Asked, k.At) = (got, t.Result.Facts!.Way, t.Result.Networks, Environment.TickCount64, DateTime.Now);
				}
			}
			else
			{
				Logger.Log("Widgets: network: " + t.Exception?.GetBaseException().GetType().Name);
			}
			if (!Gone)
			{
				Show();
				if (k.Public.Length == 0)
				{
					Say(got == null ? "No answer" : "The network changed");
				}
			}
		}), TaskScheduler.Default);
	}

	internal override void Menu(ContextMenu m)
	{
		List<string> hosts = Mine;
		List<object> l = hosts.Select(h => (object)TaskbarContextMenu.Check(h == Router ? "Router" : h, true, delegate
		{
			hosts.Remove(h);
			Keep(hosts);
		})).ToList();
		if (!hosts.Contains(Router))
		{
			l.Insert(0, TaskbarContextMenu.Check("Router", false, delegate
			{
				hosts.Insert(0, Router);
				Keep(hosts);
			}));
		}
		l.Add(TaskbarContextMenu.Sep());
		l.Add(TaskbarContextMenu.Leaf("Add a host\u2026", 0xE710, delegate
		{
			string? t = TextPrompt.Show("A name or an address to ping, like 1.1.1.1 or example.com. It is asked every five seconds while this card can be seen.", "", "Add a host")?.Trim();
			if (string.IsNullOrEmpty(t))
			{
				return;
			}
			if (!Fits(t))
			{
				AskWindow.Tell("Add a host", "\u201C" + t + "\u201D is not a name or an address.");
				return;
			}
			hosts.RemoveAll(h => string.Equals(h, t, StringComparison.OrdinalIgnoreCase));
			hosts.Insert(hosts.Count > 0 && hosts[0] == Router ? 1 : 0, t);
			Keep(hosts.Take(6).ToList());
		}));
		m.Items.Add(TaskbarContextMenu.Sub("Ping", 0xEC05, l.ToArray()));
		if (Size == "L")   // (the others have no line for it)
		{
			m.Items.Add(TaskbarContextMenu.Leaf(_facts is NetFacts now && State<Known>().Holds(now) ? "Ask for the public address again" : "Show the public address", 0xE774, AskPublic));
		}
		m.Items.Add(TaskbarContextMenu.Leaf("Copy all as text", 0xE8C8, delegate { if (_facts is NetFacts f) { Copy(AsText(f)); } }));
		m.Items.Add(TaskbarContextMenu.Leaf("Network connections", 0xE839, delegate { Open("ncpa.cpl"); }));
	}

	internal static string AsText(NetFacts f) => string.Join(Environment.NewLine, new[]
	{
		"Adapter: " + f.Name + " (" + f.Device + ")", "Link: " + NetFacts.SpeedWord(f.Speed), f.Mac.Length > 0 ? "MAC: " + f.Mac : "", f.Mtu > 0 ? "MTU: " + f.Mtu : "", f.Dhcp is bool d ? "DHCP: " + (d ? "yes" : "no") : "",
		"IPv4: " + (f.Four.Count > 0 ? string.Join(", ", f.Four) : "none"), "IPv6: " + (f.Six.Count > 0 ? string.Join(", ", f.Six) : "none"), "Gateway: " + (f.Routers.Count > 0 ? string.Join(", ", f.Routers) : "none"), "DNS: " + (f.Dns.Count > 0 ? string.Join(", ", f.Dns) : "none")
	}.Where(x => x.Length > 0));

	internal void Keep(List<string> hosts)
	{
		Item.Set["hosts"] = string.Join("\n", hosts);
		Chosen();
	}
}
