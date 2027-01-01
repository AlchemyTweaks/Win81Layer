#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

// ===== listening ports: who waits for connections on this PC, and from where one can reach it

internal sealed record Ear(string Protocol, int Port, uint Pid, string Program, string[] Services, string[] At)
{
	internal bool Everywhere => At.Any(a => a is "0.0.0.0" or "::");

	internal bool Here => At.All(a => a == "::1" || a.StartsWith("127.", StringComparison.Ordinal));

	internal string Where => Everywhere ? "Network" : Here ? "This PC" : At.First(a => a != "::1" && !a.StartsWith("127.", StringComparison.Ordinal));

	// A host of services is known by what runs in it.
	internal string Title => Services.Length > 0 && Program.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) ? Services[0] + (Services.Length > 1 ? " +" + (Services.Length - 1) : "")
		: Program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Program.Substring(0, Program.Length - 4) : Program.Length > 0 ? Program : "Process " + Pid;

	internal string Usual => Uses.GetValueOrDefault(Port, "");

	internal string Long => Protocol + " port " + Port + (Usual.Length > 0 ? ", usually " + Usual : "") + "\n" + (Program.Length > 0 ? Program : "Program not known") + ", process " + Pid + (Services.Length > 0 ? "\nServices: " + string.Join(", ", Services.Take(6)) + (Services.Length > 6 ? "\u2026" : "") : "")
		+ "\n" + (Everywhere ? "Listens on all addresses of this PC. The firewall decides who gets through." : Here ? "Listens on this PC only." : "Listens on one address.") + "\n" + string.Join(", ", At);

	// What the well known ports are used for (IANA's register, and the defaults of common servers).
	private static readonly Dictionary<int, string> Uses = new Dictionary<int, string>
	{
		[21] = "FTP", [22] = "SSH", [23] = "Telnet", [25] = "mail (SMTP)", [53] = "DNS", [80] = "HTTP", [88] = "Kerberos", [110] = "mail (POP3)", [135] = "RPC endpoint mapper", [137] = "NetBIOS names", [138] = "NetBIOS datagrams", [139] = "file sharing over NetBIOS", [143] = "mail (IMAP)",
		[389] = "LDAP", [443] = "HTTPS", [445] = "file sharing (SMB)", [500] = "IPsec", [554] = "RTSP", [636] = "LDAP over TLS", [1433] = "SQL Server", [1434] = "SQL Server Browser", [1900] = "SSDP", [2049] = "NFS", [2179] = "Hyper-V console", [3306] = "MySQL", [3389] = "Remote Desktop", [3702] = "WS-Discovery",
		[4500] = "IPsec", [5353] = "mDNS", [5355] = "LLMNR", [5357] = "WSDAPI over HTTP", [5432] = "PostgreSQL", [5900] = "VNC", [5985] = "WinRM over HTTP", [5986] = "WinRM over HTTPS", [6379] = "Redis", [7680] = "Delivery Optimization", [8080] = "HTTP", [9200] = "Elasticsearch", [27017] = "MongoDB"
	};

	// GetExtendedTcpTable and GetExtendedUdpTable say which process owns a port, the plain list of processes its name and the list of
	// services what runs in it. No process is opened.
	internal static List<Ear> Read()
	{
		List<NetTable.Line> lines = NetTable.Read();
		Dictionary<uint, string> names = new Dictionary<uint, string>();
		using (ProcessTable t = new ProcessTable())
		{
			if (t.Refresh())
			{
				foreach (ProcessRow r in t.Rows)
				{
					names[r.Pid] = r.Name;
				}
			}
		}
		return Made(lines, names, ServiceTable.Hosted());
	}

	internal static List<Ear> Made(IEnumerable<NetTable.Line> lines, Dictionary<uint, string> names, Dictionary<uint, List<string>> services) =>
		lines.Where(l => l.State == "Listening" || l.Protocol.StartsWith("UDP", StringComparison.Ordinal))
			.GroupBy(l => (l.Protocol.Substring(0, 3), l.LocalPort, l.Pid))
			.Select(g => new Ear(g.Key.Item1, g.Key.LocalPort, g.Key.Pid, names.GetValueOrDefault(g.Key.Pid, ""), services.TryGetValue(g.Key.Pid, out List<string>? s) ? s.OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToArray() : Array.Empty<string>(), g.Select(l => l.Local).Distinct().OrderBy(a => a.Contains(':') ? 1 : 0).ToArray()))
			.OrderBy(e => e.Here ? 1 : 0).ThenBy(e => e.Port).ThenBy(e => e.Protocol, StringComparer.Ordinal).ToList();

	internal static string AsText(IEnumerable<Ear> all) => string.Join(Environment.NewLine, all.Select(e => string.Join("\t", e.Protocol, e.Port, string.Join(", ", e.At), e.Program, e.Pid, string.Join(", ", e.Services))).Prepend("Protocol\tPort\tAddress\tProgram\tProcess\tServices"));

	internal static List<Ear> MadeUp() => new List<Ear>
	{
		new Ear("TCP", 22, 4120, "sshd.exe", new[] { "OpenSSH SSH Server" }, new[] { "0.0.0.0", "::" }), new Ear("TCP", 135, 1204, "svchost.exe", new[] { "Remote Procedure Call (RPC)" }, new[] { "0.0.0.0", "::" }),
		new Ear("TCP", 139, 4, "System", Array.Empty<string>(), new[] { "192.168.1.24" }), new Ear("TCP", 445, 4, "System", Array.Empty<string>(), new[] { "::" }), new Ear("TCP", 3389, 1588, "svchost.exe", new[] { "Remote Desktop Services" }, new[] { "0.0.0.0", "::" }),
		new Ear("TCP", 5357, 4, "System", Array.Empty<string>(), new[] { "::" }), new Ear("TCP", 7680, 9012, "svchost.exe", new[] { "Delivery Optimization" }, new[] { "::" }), new Ear("UDP", 5353, 2044, "chrome.exe", Array.Empty<string>(), new[] { "0.0.0.0" }),
		new Ear("TCP", 49664, 940, "lsass.exe", new[] { "Security Accounts Manager", "Web Account Manager" }, new[] { "0.0.0.0", "::" }), new Ear("TCP", 5173, 15320, "node.exe", Array.Empty<string>(), new[] { "127.0.0.1" }), new Ear("TCP", 5432, 5012, "postgres.exe", new[] { "postgresql-x64-18" }, new[] { "127.0.0.1", "::1" }),
		new Ear("TCP", 9222, 11876, "msedge.exe", Array.Empty<string>(), new[] { "127.0.0.1" }), new Ear("TCP", 27017, 6140, "mongod.exe", new[] { "MongoDB Server" }, new[] { "127.0.0.1" })
	};
}

internal sealed class PortsView : TechView
{
	private static List<Ear>? _ears;

	private static long _asked;

	private bool Wide => Item.Get("only") == "network";

	private bool Udp => Item.Get("udp") == "1";

	private List<Ear> Mine(List<Ear> all) => all.Where(e => (Udp || e.Protocol == "TCP") && (!Wide || !e.Here)).ToList();

	protected override void Show()
	{
		List<Ear>? all = Made ? Pretend == "none" ? new List<Ear>() : Ear.MadeUp() : _ears;
		if (all == null)
		{
			return;
		}
		List<Ear> l = Mine(all);
		Beside(Size == "S" || l.Count == 0 ? "" : l.Count(e => !e.Here) + " of " + l.Count + " on the network");
		Fill(Wide + "|" + string.Join("|", l.Select(e => e.Protocol + e.Port + e.Pid + e.Where)), () => l.Count == 0 ? Empty(0xE72E, Wide ? "Nothing listens on the network" : "No program listens") : Size == "S" ? Small(l) : Lines(l));
	}

	protected override void Ask()
	{
		if (_ears != null && Environment.TickCount64 - _asked < 2000)
		{
			return;   // (another card of this kind has just asked)
		}
		_asked = Environment.TickCount64;
		Read(Ear.Read, delegate(List<Ear> l)
		{
			_ears = l;
			Show();
		});
	}

	protected override long Again(long now) => now + (_ears == null ? 1500 : 10000);

	private FrameworkElement Small(List<Ear> l)
	{
		int far = l.Count(e => !e.Here);
		StackPanel s = new StackPanel
		{
			VerticalAlignment = Tone.Tiles ? VerticalAlignment.Top : VerticalAlignment.Center,
			Children =
			{
				Figure(far.ToString(CultureInfo.InvariantCulture), 44.0), Text(far == 1 ? "port on the network" : "ports on the network", Tone.Small + 1.0),
				Put(Text(Wide ? "" : l.Count - far + " more on this PC only", Tone.Small, Tone.Ink2), 0.0, 3.0)
			}
		};
		FrameworkElement p = Press(Put(s, 6.0, 0.0, 6.0), "Show the connections of this PC", All, tip: false);
		p.ToolTip = "Ports programs listen on:\n" + string.Join("\n", l.Where(e => !e.Here).Take(12).Select(e => e.Port + "  " + e.Title)) + (far > 12 ? "\n\u2026" : "");
		return Put(p, -6.0, 0.0, -6.0);
	}

	private FrameworkElement Lines(List<Ear> l)
	{
		int room = Size == "L" ? (int)(Room.Height / 26.0) : 4;
		bool more = Size == "L" && l.Count > room;
		List<UIElement> rows = l.Take(more ? room - 1 : room).Select(e =>
		{
			DockPanel d = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
			TextBlock port = Even(Text(e.Port.ToString(CultureInfo.InvariantCulture), Tone.Normal, weight: Strong, at: HorizontalAlignment.Right));
			d.Children.Add(To(new Grid { Width = 42.0, Children = { port } }, Dock.Left));
			d.Children.Add(To(Put(Even(Text(e.Where, Tone.Small, e.Here ? Tone.Ink2 : Tone.Tiles ? Tone.Ink : Tone.Sign)), 10.0, down: VerticalAlignment.Center), Dock.Right));
			d.Children.Add(Put(Text(e.Title + (e.Protocol == "UDP" ? " (UDP)" : ""), Tone.Normal), 12.0));
			FrameworkElement p = Press(Put(d, 6.0, 0.0, 6.0), "Port " + e.Port + ", " + e.Title + ", " + e.Where, All, tip: false);
			p.ToolTip = e.Long;
			return (UIElement)Put(p, -6.0, 0.0, -6.0);
		}).ToList();
		if (more)
		{
			FrameworkElement p = Press(Put(Text(l.Count - room + 1 + " more", Tone.Small + 1.0, Tone.Tiles ? Tone.Ink : Tone.Accent), 6.0, down: VerticalAlignment.Center), "Show the connections of this PC", All);
			rows.Add(Put(p, -6.0, 0.0, -6.0));
		}
		return Rows(rows, room);
	}

	// Our own list of connections, or Resource Monitor where the user prefers Windows' tools.
	private void All()
	{
		if (Made)
		{
			return;
		}
		if (SettingsStore.FastSnapshot.OwnTaskManager)
		{
			ActivityWindow.Show("Connections");
		}
		else
		{
			Open("resmon.exe");
		}
	}

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Check("Only what the network can reach", Wide, delegate(bool on)
		{
			Item.Set.Remove("only");
			if (on)
			{
				Item.Set["only"] = "network";
			}
			Chosen();
		}));
		m.Items.Add(TaskbarContextMenu.Check("UDP too", Udp, delegate(bool on)
		{
			Item.Set.Remove("udp");
			if (on)
			{
				Item.Set["udp"] = "1";
			}
			Chosen();
		}));
		m.Items.Add(TaskbarContextMenu.Leaf("Copy the list as text", 0xE8C8, delegate { if (_ears != null) { Copy(Ear.AsText(Mine(_ears))); } }));
		m.Items.Add(TaskbarContextMenu.Leaf("All connections", 0xE968, All));
	}
}

// ===== host board: several names, whether they answer, and how long their certificates are good

// What one line of the board asks for. Port 0: a ping. Free: no port was said, so a host without HTTPS is asked by a ping instead.
internal sealed record HostEntry(string Host, int Port, bool Tls, bool Free)
{
	internal string Name => (Host.Contains(':') && Port > 0 && !Free ? "[" + Host + "]" : Host) + (Port > 0 && !Free ? ":" + Port : "");

	private static readonly int[] Secure = { 443, 465, 563, 636, 853, 989, 990, 993, 995, 5061, 5986, 8443, 9443 };

	// "example.com", "https://example.com/x", "example.com:8443", "192.168.1.1", "[2001:db8::1]:443", "files:445"
	internal static HostEntry? Read(string? typed)
	{
		string t = (typed ?? "").Trim();
		bool http = false, https = false;
		int at = t.IndexOf("://", StringComparison.Ordinal);
		if (at >= 0)
		{
			http = t.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
			https = t.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
			if (!http && !https)
			{
				return null;
			}
			t = t.Substring(at + 3);
		}
		int end = t.IndexOfAny(new[] { '/', '?', '#' });
		t = end >= 0 ? t.Substring(0, end) : t;
		int port = 0;
		string host = t;
		if (t.StartsWith('['))
		{
			int close = t.IndexOf(']');
			if (close < 0)
			{
				return null;
			}
			host = t.Substring(1, close - 1);
			string rest = t.Substring(close + 1);
			if (rest.Length > 0 && (rest[0] != ':' || !Number(rest.Substring(1), out port)))
			{
				return null;
			}
		}
		else if (t.Count(c => c == ':') == 1)
		{
			host = t.Substring(0, t.IndexOf(':'));
			if (!Number(t.Substring(t.IndexOf(':') + 1), out port))
			{
				return null;
			}
		}
		if (host.Length is 0 or > 253 || Uri.CheckHostName(host) == UriHostNameType.Unknown)
		{
			return null;
		}
		host = host.ToLowerInvariant();
		if (port > 0)
		{
			return new HostEntry(host, port, https || Array.IndexOf(Secure, port) >= 0, false);
		}
		return https ? new HostEntry(host, 443, true, false) : http ? new HostEntry(host, 80, false, false)
			: IPAddress.TryParse(host, out _) || !host.Contains('.') ? new HostEntry(host, 0, false, true) : new HostEntry(host, 443, true, true);

		static bool Number(string s, out int n) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n) && n is > 0 and < 65536;
	}
}

internal sealed record HostState(bool Up, int Ms, string Word, DateTime At)
{
	internal DateTime? Ends;

	// What is wrong with the certificate beside its time: for another name, not trusted.
	internal string Trouble = "";

	internal string Issuer = "";

	// Since when it is up or down, as far as this card has seen it.
	internal DateTime Since = At;

	internal int? Days(DateTime now) => Ends is DateTime e ? (int)Math.Floor((e - now).TotalDays) : null;

	internal const int Soon = 14;

	internal bool Good(DateTime now) => Up && Trouble.Length == 0 && Days(now) is null or >= Soon;

	internal string CertWord(DateTime now) => Trouble.Length > 0 ? Trouble : Days(now) is not int d ? "" : d < 0 ? "expired" : d == 0 ? "ends today" : d == 1 ? "1 day left" : d + " days left";
}

internal static class HostCheck
{
	// In place of the network, for the tests: what a host answers, and whether an adapter of this PC is connected.
	internal static (Func<HostEntry, Task<HostState>> One, Func<bool> Net)? Fake;

	internal static Task<HostState> Ask(HostEntry e) => Fake is { } f ? f.One(e) : One(e);

	internal static bool Network() => Fake is { } f ? f.Net() : NetworkInterface.GetIsNetworkAvailable();

	// A name is looked up, its port opened, and where it speaks TLS the handshake is made to read the certificate. Nothing else is said
	// to it. (Windows itself may fetch a certificate between that the host left out.)
	internal static async Task<HostState> One(HostEntry e)
	{
		DateTime now = DateTime.Now;
		using CancellationTokenSource stop = new CancellationTokenSource(6000);
		try
		{
			IPAddress[] at = IPAddress.TryParse(e.Host, out IPAddress? ip) ? new[] { ip } : await Dns.GetHostAddressesAsync(e.Host, stop.Token).ConfigureAwait(false);
			if (at.Length == 0)
			{
				return new HostState(false, 0, "Name not found", now);
			}
			if (e.Port == 0)
			{
				return await Ping(at[0], "", now).ConfigureAwait(false);
			}
			string why;
			using (TcpClient c = new TcpClient())   // (for both kinds of addresses, or for the old one alone where IPv6 is off)
			{
				long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
				try
				{
					await c.ConnectAsync(at, e.Port, stop.Token).ConfigureAwait(false);
					HostState s = new HostState(true, (int)Math.Round(System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds), "", now);
					return e.Tls ? await Certificate(c, e, s, stop.Token).ConfigureAwait(false) : s;
				}
				catch (SocketException ex)
				{
					why = ex.SocketErrorCode == SocketError.ConnectionRefused ? "Port " + e.Port + " is closed" : ex.SocketErrorCode is SocketError.HostUnreachable or SocketError.NetworkUnreachable ? "Not reachable" : "No answer";
				}
				catch (OperationCanceledException)
				{
					why = "No answer";
				}
			}
			return e.Free ? await Ping(at[0], why, now).ConfigureAwait(false) : new HostState(false, 0, why, now);
		}
		catch (SocketException ex)
		{
			return new HostState(false, 0, ex.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData ? "Name not found" : ex.SocketErrorCode is SocketError.TryAgain or SocketError.NoRecovery ? "DNS does not answer" : "No answer", now);
		}
		catch (OperationCanceledException)
		{
			return new HostState(false, 0, "No answer", now);
		}
		catch (Exception ex)   // (one odd host must not take the answers of the others away)
		{
			Logger.Log("Widgets: hosts: " + ex.GetType().Name);
			return new HostState(false, 0, "No answer", now);
		}
	}

	private static async Task<HostState> Ping(IPAddress at, string otherwise, DateTime now)
	{
		try
		{
			using Ping p = new Ping();
			PingReply r = await p.SendPingAsync(at, 2000).ConfigureAwait(false);
			return r.Status == IPStatus.Success ? new HostState(true, (int)r.RoundtripTime, otherwise.Length > 0 ? "ping only" : "", now) : new HostState(false, 0, otherwise.Length > 0 ? otherwise : "No answer", now);
		}
		catch (Exception ex) when (ex is PingException or ArgumentException or NotSupportedException)   // (0.0.0.0, as filters of names answer, cannot be pinged)
		{
			return new HostState(false, 0, otherwise.Length > 0 ? otherwise : "No answer", now);
		}
	}

	private static async Task<HostState> Certificate(TcpClient c, HostEntry e, HostState s, CancellationToken stop)
	{
		DateTime? ends = null;
		string issuer = "", trouble = "";
		try
		{
			using SslStream tls = new SslStream(c.GetStream(), false, delegate(object _, X509Certificate? cert, X509Chain? chain, SslPolicyErrors errors)
			{
				// (looked at, not trusted: no word is exchanged with the host after this)
				if (cert != null)
				{
					using X509Certificate2 two = new X509Certificate2(cert);
					(ends, issuer) = (two.NotAfter, two.GetNameInfo(X509NameType.SimpleName, true));
				}
				trouble = Trouble(errors, chain?.ChainStatus.Select(x => x.Status) ?? Enumerable.Empty<X509ChainStatusFlags>());
				return true;
			});
			await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = e.Host, CertificateRevocationCheckMode = X509RevocationMode.NoCheck }, stop).ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is AuthenticationException or IOException or OperationCanceledException or SocketException)
		{
			trouble = ends == null ? "no TLS" : trouble;
		}
		return s with { Ends = ends, Issuer = issuer, Trouble = trouble };
	}

	// (that it has run out is said by its days)
	internal static string Trouble(SslPolicyErrors errors, IEnumerable<X509ChainStatusFlags> chain) =>
		(errors & SslPolicyErrors.RemoteCertificateNameMismatch) != 0 ? "for another name" : (errors & SslPolicyErrors.RemoteCertificateChainErrors) != 0 && chain.Any(f => f is not (X509ChainStatusFlags.NoError or X509ChainStatusFlags.NotTimeValid)) ? "not trusted" : "";
}

internal sealed class HostsView : TechView
{
	private const int Most = 12, Every = 300000;

	private static readonly ConcurrentDictionary<string, HostState> Known = new ConcurrentDictionary<string, HostState>(StringComparer.Ordinal);

	// What goes on belongs to the card, not to its view: a card that is built again while it asks gets the answers all the same.
	private sealed class Turn
	{
		internal long Asked;

		// How long until the next one: shorter when the last one may only say that the network is not there yet.
		internal int Wait = Every;

		// ByHand: the user has just added a host and wants to know.
		internal bool Busy, ByHand;

		// So many turns one after the other without a network, or not believed though there is one; and what stands beside the name then.
		internal int Without, Doubts;

		internal string Word = "";

		// Nothing was believed yet since the card came, or since it could not ask for longer than usual: the PC has slept, perhaps.
		internal bool First = true;

		// Those that did not answer then, while others did. They are asked once more before it is believed.
		internal HashSet<string> Unsure = new HashSet<string>(StringComparer.Ordinal);

		internal HashSet<string> Names = new HashSet<string>(StringComparer.Ordinal);

		// The view that stands there now.
		internal Action? Done;
	}

	internal static List<HostEntry> Entries(string? kept) => (kept ?? "").Split('\n').Select(HostEntry.Read).OfType<HostEntry>().DistinctBy(e => e.Name).Take(Most).ToList();

	private List<HostEntry> Mine => Made && Item.Get("hosts") == null && Pretend != "none" ? Entries("example.com\nintranet.contoso.com\n192.168.1.1\nmail.contoso.com:993\nshop.contoso.com\nfiles:445") : Entries(Item.Get("hosts"));

	private static HostState? MadeUp(HostEntry e, string state)
	{
		DateTime now = MadeNow;
		if (state == "error")
		{
			return new HostState(false, 0, e.Port == 0 ? "No answer" : "Name not found", now) { Since = now.AddMinutes(-26.0) };
		}
		return e.Name switch
		{
			"intranet.contoso.com" => new HostState(true, 4, "", now) { Ends = now.AddDays(9.4), Issuer = "Contoso CA", Since = now.AddDays(-3.0) },
			"192.168.1.1" => new HostState(true, 1, "", now), "mail.contoso.com:993" when state == "waking" => new HostState(true, 12, "", now), "mail.contoso.com:993" => new HostState(false, 0, "No answer", now) { Since = now.AddMinutes(-12.0) },
			"shop.contoso.com" => new HostState(true, 31, "", now) { Ends = now.AddDays(203.0), Issuer = "Contoso CA", Trouble = state == "odd" ? "for another name" : "" }, "files:445" => new HostState(true, 2, "", now),
			_ => new HostState(true, 18, "", now) { Ends = now.AddDays(61.5), Issuer = "Contoso CA" }
		};
	}

	// (a card on a PC without a network keeps what it knew)
	private string Doubt => Made ? Pretend == "offline" ? "No network" : "" : State<Turn>().Word;

	private bool Unsure(HostEntry e) => Made ? Pretend == "waking" && e.Port == 993 : State<Turn>().Unsure.Contains(e.Name);

	private HostState? StateOf(HostEntry e) => Made ? MadeUp(e, Pretend) : Known.TryGetValue(e.Name, out HostState? s) ? s : null;

	protected override void Show()
	{
		List<HostEntry> mine = Mine;
		if (mine.Count == 0)
		{
			Beside("");
			Fill("none", () => Empty(0xE968, "No hosts yet", "", "Add a host", Add));
			return;
		}
		HostState?[] s = mine.Select(StateOf).ToArray();
		DateTime? last = s.OfType<HostState>().Select(x => (DateTime?)x.At).Max();
		Beside(State<Turn>().Busy ? "Checking\u2026" : Doubt.Length > 0 ? Size == "S" ? "" : Doubt : last is DateTime t ? t.ToString("HH:mm", CultureInfo.InvariantCulture) : "");
		Fill(Doubt + "|" + string.Join("|", mine.Select((e, i) => e.Name + s[i]?.Up + s[i]?.Ms + s[i]?.Word + s[i]?.CertWord(Now) + s[i]?.At.Ticks + Unsure(e))), () => Size == "S" ? Small(mine, s) : Lines(mine, s));
	}

	protected override void Ask() => Check(false);

	internal void Check(bool now)
	{
		Turn t = State<Turn>();
		HostEntry[] mine = Mine.ToArray();
		if (Made || t.Busy || mine.Length == 0 || !now && t.Asked != 0 && Environment.TickCount64 - t.Asked < t.Wait - 500 && mine.All(e => t.Names.Contains(e.Name)))
		{
			return;
		}
		bool byHand = now || t.ByHand;
		t.First |= t.Asked != 0 && Environment.TickCount64 - t.Asked > t.Wait + 5000;   // (the time of a sleep is counted)
		t.Asked = Environment.TickCount64;
		t.Names = mine.Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
		(t.Busy, t.ByHand) = (true, false);
		Show();
		(string Name, HostState State)[]? got = null;
		bool net = true;
		Later(async delegate
		{
			got = await Task.WhenAll(mine.Select(async e => (e.Name, State: await HostCheck.Ask(e).ConfigureAwait(false)))).ConfigureAwait(false);
			net = HostCheck.Network();
			return true;
		}, static _ => { }, delegate
		{
			t.Busy = false;
			if (got != null)
			{
				Settle(t, got, net, byHand);
			}
			t.Done?.Invoke();
		});
	}

	// A turn in which no host answers says more about this PC's network than about the hosts: after sleep and at sign-in it is not there
	// yet. Such a turn is not written down, the board keeps what it knew and since when, and asks again after 15 seconds, then after 30.
	// The third time it is believed, unless no adapter is connected at all: then it goes on, once a minute. What the user has asked for is
	// believed at once.
	// Near hosts answer before the way to the others is there: this PC itself, the router, a virtual machine, while names are not answered yet
	// or the VPN is not up. So at the first turn one that fails, and was not known to be down, keeps what was known and is asked once more;
	// the second time it is believed, however long the card was covered between.
	private static void Settle(Turn t, (string Name, HostState State)[] got, bool net, bool byHand)
	{
		static bool News((string Name, HostState State) g) => !g.State.Up && (!Known.TryGetValue(g.Name, out HostState? had) || had.Up);
		bool none = got.All(g => !g.State.Up), early = net && none && got.Any(News) && !byHand && t.Doubts < 2, doubt = !net || early;
		t.Unsure = !doubt && !none && !byHand && t.First ? got.Where(g => News(g) && !t.Unsure.Contains(g.Name)).Select(g => g.Name).ToHashSet(StringComparer.Ordinal) : new HashSet<string>();
		foreach ((string name, HostState s) in got.Where(g => g.State.Up || !doubt && !t.Unsure.Contains(g.Name)))
		{
			Known[name] = Known.TryGetValue(name, out HostState? had) && had.Up == s.Up ? s with { Since = had.Since } : s;
		}
		t.Wait = doubt ? 15000 << Math.Min(net ? t.Doubts : t.Without, 2) : t.Unsure.Count > 0 ? 15000 : Every;
		(t.Without, t.Doubts) = (net ? 0 : t.Without + 1, early ? t.Doubts + 1 : 0);
		t.Word = !doubt ? "" : net ? "No answer yet" : "No network";
		t.First &= doubt;
	}

	internal override FrameworkElement Build()
	{
		State<Turn>().Done = Done;
		return base.Build();
	}

	internal override void Dispose()
	{
		Turn t = State<Turn>();
		if (t.Done == Done)
		{
			t.Done = null;
		}
		base.Dispose();
	}

	private void Done()
	{
		Show();
		Owner?.Soon();   // (the moment of the next turn is another one now)
	}

	protected override long Again(long now)
	{
		Turn t = State<Turn>();
		List<HostEntry> mine = Mine;
		return mine.Count == 0 ? long.MaxValue : t.Asked == 0 || !t.Busy && mine.Any(e => !t.Names.Contains(e.Name)) ? now + 1000 : Math.Max(now + 1000, t.Asked + t.Wait);
	}

	// For the tests: what is known of a host, how long until the next turn, and time that goes by.
	internal static HostState? Of(string name) => Known.GetValueOrDefault(name);

	internal int Wait => State<Turn>().Wait;

	internal void Pass(int ms) => State<Turn>().Asked -= ms;

	private string Long(HostEntry e, HostState? s)
	{
		string doubt = Doubt.Length > 0 ? "\n" + Doubt + (Doubt == "No network" ? ": no adapter of this PC is connected." : " from any host: perhaps the network is not there yet.") + " It is asked again soon. Click to ask now." : Unsure(e) ? "\nNo answer yet: perhaps the way to it is not there yet. It is asked again soon. Click to ask now." : "";
		if (s == null)
		{
			return e.Name + (doubt.Length > 0 ? doubt : "\nNot asked yet.");
		}
		string what = e.Port == 0 || s.Word == "ping only" ? "a ping" : "port " + e.Port;
		string more = s.Up ? "Answers " + what + " in " + PingLog.Ms(s.Ms) + "." : s.Word + ".";
		string cert = s.Ends is DateTime ends ? "\nCertificate of " + (s.Issuer.Length > 0 ? s.Issuer : "an unknown issuer") + ", good until " + ends.ToString("d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture) + (s.Trouble.Length > 0 ? " (" + s.Trouble + ")" : "") + "." : s.Trouble.Length > 0 ? "\nNo certificate could be read: " + s.Trouble + "." : "";
		return e.Name + "\n" + more + cert + "\nAsked at " + s.At.ToString("HH:mm", CultureInfo.InvariantCulture) + (doubt.Length > 0 ? "." + doubt : ", again every 5 minutes while the card can be seen. Click to ask now.");
	}

	private FrameworkElement Small(List<HostEntry> mine, HostState?[] s)
	{
		int unsure = mine.Count(Unsure), up = Enumerable.Range(0, mine.Count).Count(i => s[i]?.Up == true && !Unsure(mine[i])), known = s.Count(x => x != null);
		int worst = Enumerable.Range(0, mine.Count).Where(i => s[i] is HostState h && !h.Good(Now) && !Unsure(mine[i])).OrderBy(i => s[i]!.Up ? 1 : 0).DefaultIfEmpty(-1).First();
		StackPanel p = new StackPanel { VerticalAlignment = Tone.Tiles ? VerticalAlignment.Top : VerticalAlignment.Center };
		p.Children.Add(Figure(known == 0 ? "\u2026" : up + "/" + mine.Count, 36.0));
		p.Children.Add(Text((up == 1 ? "host" : "hosts") + (Doubt.Length > 0 ? " answered" : up == 1 ? " answers" : " answer"), Tone.Small + 1.0));
		int? least = s.Select(x => x?.Days(Now)).Min();
		// (what it knows is from before then, and that it cannot ask now is the more important)
		p.Children.Add(Put(Doubt.Length > 0 ? Said(null, Doubt) : worst >= 0 ? Said(false, mine[worst].Host) : unsure > 0 ? Said(null, unsure + " asked again") : Said(known > 0 ? true : null, least is int d ? "Certificates " + d + " d" : "All is well"), 0.0, 6.0));
		FrameworkElement b = Press(Put(p, 6.0, 0.0, 6.0), "Ask the hosts now", delegate { Check(true); }, tip: false);
		b.ToolTip = string.Join("\n", mine.Select((e, i) => e.Name + "  " + (Unsure(e) ? "No answer yet" : s[i] is HostState h ? (h.Up ? PingLog.Ms(h.Ms) : h.Word) + (h.CertWord(Now) is { Length: > 0 } c ? ", certificate " + c : "") : "\u2026"))) + "\nClick to ask now.";
		return Put(b, -6.0, 0.0, -6.0);
	}

	private FrameworkElement Lines(List<HostEntry> mine, HostState?[] s)
	{
		bool large = Size == "L";
		int room = large ? Math.Clamp(mine.Count, 5, 7) : 4;
		// (what is wrong comes first when there is no room for all)
		IEnumerable<int> order = Enumerable.Range(0, mine.Count);
		order = mine.Count > room ? order.OrderBy(i => s[i] is not HostState h || Unsure(mine[i]) ? 2 : !h.Up ? 0 : !h.Good(Now) ? 1 : 3) : order;
		return Rows(order.Take(room).Select(i =>
		{
			(HostEntry e, HostState? h) = (mine[i], s[i]);
			bool unsure = Unsure(e);
			bool? good = h == null || unsure ? null : h.Good(Now);
			string time = unsure ? large ? "" : "No answer yet" : h == null ? "\u2026" : h.Up ? PingLog.Ms(h.Ms) : large ? "" : h.Word, cert = h?.Up == true && !unsure ? h.CertWord(Now) : "";
			DockPanel d = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
			d.Children.Add(To(Put(Mark(good), 0.0, 0.0, 9.0, down: VerticalAlignment.Center), Dock.Left));
			if (!large)
			{
				if (h?.Up == true && cert.Length > 0)
				{
					d.Children.Add(To(Put(Even(Text(cert, Tone.Small, h.Good(Now) ? Tone.Ink2 : Tone.Hot)), 8.0, down: VerticalAlignment.Center), Dock.Right));
				}
				else
				{
					d.Children.Add(To(Put(Even(Text(time, Tone.Small, h?.Up == false ? Tone.Hot : Tone.Ink2)), 8.0, down: VerticalAlignment.Center), Dock.Right));
				}
				d.Children.Add(Text(e.Name, Tone.Normal, weight: Strong));
			}
			else
			{
				d.Children.Add(To(Put(Even(Text(time, Tone.Small + 1.0, Tone.Ink2)), 8.0, down: VerticalAlignment.Center), Dock.Right));
				StackPanel two = new StackPanel { Children = { Text(e.Name, Tone.Normal, weight: Strong) } };
				string under = unsure ? "No answer yet, asked again soon" : h == null ? Doubt.Length > 0 ? Doubt : "Not asked yet" : !h.Up ? h.Word + (Between(h.Since, Now) is { TotalMinutes: >= 1.0 } down ? " for " + TechView.Span(down) : "") : cert.Length > 0 ? "Certificate " + cert : h.Word == "ping only" ? "Answers a ping, HTTPS does not" : e.Port == 0 ? "Answers a ping" : "Port " + e.Port + " is open";
				two.Children.Add(Put(Text(under, Tone.Small, good == false ? Tone.Hot : Tone.Ink2), 0.0, 1.0));
				d.Children.Add(two);
			}
			FrameworkElement p = Press(Put(d, 6.0, 0.0, 6.0), e.Name + ": " + (unsure ? "no answer yet" : h == null ? "not asked yet" : h.Up ? "answers" : h.Word), delegate { Check(true); }, tip: false);
			p.ToolTip = Long(e, h);
			return (UIElement)Put(p, -6.0, 0.0, -6.0);
		}), room);
	}

	private void Keep(IEnumerable<HostEntry> l)
	{
		Item.Set["hosts"] = string.Join("\n", l.Select(e => e.Port == 443 && !e.Free ? "https://" + (e.Host.Contains(':') ? "[" + e.Host + "]" : e.Host) : e.Name));
		Chosen();
	}

	private void Add()
	{
		if (Made)
		{
			return;
		}
		string? t = TextPrompt.Show("A name or an address, with a port if you like: example.com, 192.168.1.1, files:445. Where the host speaks HTTPS its certificate is looked at too.", "", "Add a host");
		if (string.IsNullOrWhiteSpace(t))
		{
			return;
		}
		if (HostEntry.Read(t) is not HostEntry e)
		{
			AskWindow.Tell("Add a host", "\u201C" + t.Trim() + "\u201D is not a name, an address or a name with a port.");
			return;
		}
		List<HostEntry> l = Mine;
		l.RemoveAll(x => x.Name == e.Name);
		if (l.Count >= Most)
		{
			AskWindow.Tell("Add a host", "The board has room for " + Most + " hosts. Take one away first.");
			return;
		}
		l.Add(e);
		State<Turn>().ByHand = true;
		Keep(l);
	}

	internal override void Menu(ContextMenu m)
	{
		List<HostEntry> l = Mine;
		m.Items.Add(TaskbarContextMenu.Leaf("Add a host\u2026", 0xE710, Add));
		if (l.Count > 0)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Ask now", 0xE72C, delegate { Check(true); }));
			m.Items.Add(TaskbarContextMenu.Sub("Take away", 0xE738, l.Select(e => (object)TaskbarContextMenu.Leaf(e.Name, delegate { Keep(Mine.Where(x => x.Name != e.Name)); })).ToArray()));
		}
	}
}
