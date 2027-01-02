#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// Part of WidgetTechDiagnostics: the cards for IT as they behave on the desktop, where they ask, are built again while an answer is on its
// way, and meet what is broken. Everything they ask is a fake in memory: no host, no network, no service, no recorder, no clipboard.
// Only read from Windows, once each, because no fake can stand for it: signatures, a link of the Store, the System log, the disks, who may
// write to its folders. Written: two small texts and a link to one of them, in a folder of its own below the output, which goes at the end.
internal static class WidgetTechLive
{
	private static void Rest(int ms)
	{
		DispatcherFrame f = new DispatcherFrame();
		DispatcherTimer t = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Background, delegate { f.Continue = false; }, Dispatcher.CurrentDispatcher);
		Dispatcher.PushFrame(f);
		t.Stop();
	}

	private static bool Until(Func<bool> done, int ms = 4000)
	{
		for (long end = Environment.TickCount64 + ms; !done();)
		{
			if (Environment.TickCount64 > end)
			{
				return false;
			}
			Rest(15);
		}
		return true;
	}

	private static T? Wait<T>(Task<T> t) => Until(() => t.IsCompleted) && t.IsCompletedSuccessfully ? t.Result : default;

	// A card as it stands on the desktop, only without its window.
	private sealed class Stand<T> where T : TechView, new()
	{
		internal readonly T View;

		private readonly FrameworkElement _root;

		internal Stand(WidgetItem item)
		{
			WidgetKind k = WidgetKind.Find(item.Kind)!;
			(double w, double h) = Widgets.SizeOf(item.Size, k);
			View = new T { Item = item, Live = true, Tone = WidgetTone.Of(StyleKind.Mac, true).For(k, item.Size), Room = new Size(w - 28.0, h - 48.0), AsideText = new TextBlock() };
			_root = View.Build();
			View.Refresh();   // (as it is built: shows only)
		}

		internal string Aside => View.AsideText!.Text;

		internal string Says
		{
			get
			{
				_root.Measure(View.Room);
				_root.Arrange(new Rect(View.Room));
				_root.UpdateLayout();
				return string.Join(" | ", Inside(_root).OfType<TextBlock>().Select(t => t.Text).Where(t => t.Length > 1));
			}
		}
	}

	private static IEnumerable<DependencyObject> Inside(DependencyObject of) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(of)).Select(i => VisualTreeHelper.GetChild(of, i)).SelectMany(c => Inside(c).Prepend(c));

	private static WidgetItem Item(string kind, string size, string? name = null, string value = "")
	{
		WidgetItem i = new WidgetItem { Kind = kind, Size = size, Screen = "none" };
		if (name != null)
		{
			i.Set[name] = value;
		}
		return i;
	}

	private static string _out = "";

	internal static void Run(Action<string, bool, string> check, string outDir)
	{
		_out = outDir;
		foreach ((string name, Action<Action<string, bool, string>> part) in new (string, Action<Action<string, bool, string>>)[] { ("hosts", Hosts), ("public-address", Public), ("recorder", Recorder), ("empty-choice", Empty), ("sysinternals", Tools), ("on-disk", OnDisk), ("hashes", Hash), ("clipboard", Clipboard_), ("services", Services), ("no-network", NoNetwork), ("first-look", FirstLook), ("event-log", Log), ("disks", Disks), ("windows", Really), ("clock", Clock), ("consoles", Consoles) })
		{
			try
			{
				part(check);
			}
			catch (Exception ex)
			{
				check("tech-live-" + name, false, ex.ToString());
			}
		}
	}

	// ----- tech-1

	private static void Hosts(Action<string, bool, string> check)
	{
		// a name that a filter answers with 0.0.0.0: .NET refuses to ping that before anything is sent
		Task<HostState> odd = HostCheck.One(new HostEntry("0.0.0.0", 0, false, true));
		HostState? s = Wait(odd);
		check("hosts-odd-answer", s is { Up: false, Word: "No answer" }, odd.Exception?.GetBaseException().Message ?? "");
		TaskCompletionSource<bool> go = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		int asked = 0;
		bool breaks = false;
		HostCheck.Fake = (async e =>
		{
			Interlocked.Increment(ref asked);
			await go.Task;
			return breaks ? throw new InvalidOperationException("odd") : new HostState(true, 7, "", DateTime.Now);
		}, () => true);
		try
		{
			WidgetItem i = Item("hosts", "L", "hosts", "one.test\ntwo.test");
			Stand<HostsView> small = new Stand<HostsView>(i);
			small.View.Refresh();
			bool busy = small.Aside == "Checking\u2026" && Until(() => asked == 2);
			small.View.Dispose();   // another size, or light and dark, while it asks
			Stand<HostsView> large = new Stand<HostsView>(i);
			go.SetResult(true);
			bool came = Until(() => HostsView.Of("one.test")?.Up == true && large.Aside != "Checking\u2026", 2000);
			string says = large.Says;
			large.View.Check(true);
			bool again = Until(() => asked == 4 && large.Aside != "Checking\u2026", 2000);
			check("hosts-built-again", busy && came && again && says.Contains("7 ms"), "busy " + busy + ", came " + came + ", again " + again + ", asked " + asked + ": " + says);
			breaks = true;
			large.View.Check(true);
			bool failed = Until(() => asked == 6 && large.Aside != "Checking\u2026", 2000);
			breaks = false;
			large.View.Check(true);
			check("hosts-after-a-fault", failed && Until(() => asked == 8 && large.Aside != "Checking\u2026", 2000), "asked " + asked + ", " + large.Aside);
			large.View.Dispose();
		}
		finally
		{
			HostCheck.Fake = null;
		}
	}

	// ----- tech-11

	private static void NoNetwork(Action<string, bool, string> check)
	{
		bool up = true, net = true;
		int asked = 0;
		HostCheck.Fake = (e =>
		{
			Interlocked.Increment(ref asked);
			return Task.FromResult(up || e.Host == "here.test" ? new HostState(true, 7, "", DateTime.Now) : new HostState(false, 0, "Name not found", DateTime.Now));
		}, () => net);
		try
		{
			Stand<HostsView> c = new Stand<HostsView>(Item("hosts", "L", "hosts", "a.test\nb.test"));
			void Turn(bool byHand)
			{
				int had = asked;
				c.View.Pass(600000);
				c.View.Check(byHand);
				Until(() => asked > had && c.Aside != "Checking\u2026", 2000);
			}
			Turn(false);
			DateTime since = HostsView.Of("a.test")!.Since;
			(up, net) = (false, false);   // it wakes up, and Wi-Fi is not there yet
			Turn(false);
			bool kept = HostsView.Of("a.test") is { Up: true } a && a.Since == since && c.View.Wait == 15000 && c.Aside == "No network" && c.Says.Contains("7 ms");
			string says = c.Aside + ", " + c.View.Wait;
			Turn(true);
			Turn(false);
			Turn(false);
			bool longer = c.View.Wait == 60000 && HostsView.Of("a.test")!.Up && c.Aside == "No network";
			net = true;   // connected, but names are not answered yet
			Turn(false);
			bool early = HostsView.Of("a.test")!.Up && c.View.Wait == 15000 && c.Aside == "No answer yet";
			up = true;
			Turn(false);
			bool back = HostsView.Of("a.test") is { Up: true } b && b.Since == since && c.View.Wait == 300000 && c.Aside.Contains(':');
			check("hosts-no-network", kept && longer && early && back, "kept " + kept + " (" + says + "), longer " + longer + ", early " + early + ", back " + back);
			up = false;   // they are down, and the network is fine
			Turn(false);
			Turn(false);
			bool not = HostsView.Of("a.test")!.Up && c.View.Wait == 30000;
			Turn(false);
			bool believed = HostsView.Of("a.test") is { Up: false, Word: "Name not found" } && c.View.Wait == 300000;
			int had2 = asked;
			Turn(false);   // (that they are still down is no news)
			bool still = c.View.Wait == 300000 && asked == had2 + 2;
			up = true;
			Turn(false);
			up = false;
			Turn(true);
			check("hosts-really-down", not && believed && still && HostsView.Of("a.test") is { Up: false } && c.View.Wait == 300000, "not at once " + not + ", believed " + believed + ", still " + still + ", by hand at once");
			c.View.Dispose();
			// a near host answers at once after a sleep, and the way to the others is not there yet
			c = new Stand<HostsView>(Item("hosts", "L", "hosts", "here.test\nfar.test"));
			void Later(int ms)
			{
				int had = asked;
				c.View.Pass(ms);
				c.View.Check(false);
				Until(() => asked > had && c.Aside != "Checking\u2026", 2000);
			}
			(up, net) = (true, true);
			Later(0);
			since = HostsView.Of("far.test")!.Since;
			up = false;
			Later(3600000);   // it has slept for an hour
			bool keeps = HostsView.Of("far.test") is { Up: true } f && f.Since == since && HostsView.Of("here.test")!.Up && c.View.Wait == 15000 && c.Says.Contains("No answer yet");
			says = c.Says;
			up = true;
			Later(15000);   // the VPN is up
			bool well = HostsView.Of("far.test") is { Up: true } g && g.Since == since && c.View.Wait == 300000 && !c.Says.Contains("No answer yet");
			net = false;   // it sleeps again, and then there is no network first
			up = false;
			Later(3600000);
			net = true;
			Later(15000);
			bool then = HostsView.Of("far.test")!.Up && c.View.Wait == 15000;
			Later(15000);
			bool second = HostsView.Of("far.test") is { Up: false } && c.View.Wait == 300000;
			check("hosts-near-one-first", keeps && well && then && second, "keeps " + keeps + ", well " + well + ", after no network " + then + ", believed the second time " + second + ": " + says);
			up = true;
			Later(300000);
			up = false;
			Later(300000);   // in the ordinary rhythm one that is down is down at once
			check("hosts-one-down", HostsView.Of("far.test") is { Up: false } && HostsView.Of("here.test")!.Up && c.View.Wait == 300000, c.Aside);
			c.View.Dispose();
			// one that was never asked, when the launcher starts
			c = new Stand<HostsView>(Item("hosts", "M", "hosts", "here.test\nc.test"));
			c.View.Refresh();
			bool not2 = Until(() => c.Says.Contains("No answer yet"), 2000) && HostsView.Of("c.test") == null && c.View.Wait == 15000;
			Later(600000);   // (another window lay over the card meanwhile)
			check("hosts-never-asked", not2 && HostsView.Of("c.test") is { Up: false } && c.View.Wait == 300000, "not at once " + not2);
			c.View.Dispose();
		}
		finally
		{
			HostCheck.Fake = null;
		}
	}

	// ----- tech-3

	private static void Public(Action<string, bool, string> check)
	{
		static NetFacts Home() => new NetFacts { Name = "Ethernet", What = "Ethernet", Speed = 1000000000L, Four = { "192.168.1.24/24" }, Routers = { "192.168.1.1" }, Dns = { "192.168.1.1" } };
		static NetFacts Tunnel() => new NetFacts { Name = "Work VPN", What = "VPN", Speed = 100000000L, Four = { "10.8.0.2/24" }, Routers = { "10.8.0.1" }, Dns = { "10.8.0.1" } };
		NetFacts now = Home();
		string seen = "198.51.100.1";
		int asked = 0;
		TaskCompletionSource<bool>? hold = null;
		NetFacts.Fake = () => now;
		NetworkView.Fake = h => Task.FromResult((h, 5, ""));
		NetInfo.Fake = async delegate
		{
			Interlocked.Increment(ref asked);
			string s = seen;
			if (hold != null)
			{
				await hold.Task;
			}
			return s;
		};
		try
		{
			// the address the launcher remembers is the one of this network only
			NetInfo.ForgetPublicIp();
			string? first = Wait(NetInfo.PublicIpAsync()), second = Wait(NetInfo.PublicIpAsync());
			bool once = first == seen && second == seen && asked == 1;
			NetInfo.ForgetPublicIp();
			seen = "203.0.113.9";
			string? other = Wait(NetInfo.PublicIpAsync());
			hold = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			NetInfo.ForgetPublicIp();
			Task<string?> late = NetInfo.PublicIpAsync();
			NetInfo.ForgetPublicIp();   // (the network changes while the answer is on its way)
			hold.SetResult(true);
			Wait(late);
			hold = null;
			seen = "198.51.100.1";
			string? after = Wait(NetInfo.PublicIpAsync());
			check("public-address-forgotten", once && other == "203.0.113.9" && after == "198.51.100.1", first + " " + second + " " + other + " " + after + ", asked " + asked);

			// at home, and it is remembered; then behind a VPN
			Stand<NetworkView> c = new Stand<NetworkView>(Item("network", "L"));
			c.View.Refresh();
			Until(() => c.Says.Contains("192.168.1.24"));
			c.View.AskPublic();
			bool home = Until(() => c.Says.Contains("198.51.100.1"));
			(now, seen) = (Tunnel(), "203.0.113.9");
			c.View.AskPublic();
			bool vpn = Until(() => c.Says.Contains("203.0.113.9")) && !c.Says.Contains("198.51.100.1") && c.Says.Contains("10.8.0.2");
			check("public-address-behind-vpn", home && vpn, c.Says);
			// the same address in this network, and yet another network
			NetInfo.ForgetPublicIp();
			c.View.Refresh();
			bool gone = Until(() => !c.Says.Contains("203.0.113.9")) && c.Says.Contains("Show");
			// it changes while it is asked: the answer belongs to neither
			hold = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			c.View.AskPublic();
			bool asking = Until(() => c.Says.Contains("Asking"));
			Rest(50);
			now = Home();
			hold.SetResult(true);
			bool neither = Until(() => !c.Says.Contains("Asking")) && c.Says.Contains("Show") && !c.Says.Contains("203.0.113.9") && c.Aside == "The network changed";
			hold = null;
			check("public-address-between", gone && asking && neither, "gone " + gone + ", asking " + asking + ", neither " + neither + ": " + c.Says);
			// it does not stand there for ever
			c.View.AskPublic();
			bool there = Until(() => c.Says.Contains("203.0.113.9"));
			NetworkView.Lasts = 0;
			c.View.Refresh();
			check("public-address-ages", there && Until(() => !c.Says.Contains("203.0.113.9"), 1500) && c.Says.Contains("Show"), c.Says);
			// the router of the network before is still waited for when the new address comes
			NetworkView.Lasts = 600000;
			TaskCompletionSource<bool> slow = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			int pings = 0;
			NetworkView.Fake = async h =>
			{
				Interlocked.Increment(ref pings);
				await slow.Task;
				return (h, -1, "");
			};
			Rest(60);
			c.View.Refresh();
			bool under = Until(() => pings == 2) && c.Says.Contains("192.168.1.24");
			(now, seen) = (Tunnel(), "203.0.113.77");
			c.View.AskPublic();
			bool shown = Until(() => c.Says.Contains("203.0.113.77")) && c.Says.Contains("10.8.0.2");
			slow.SetResult(true);
			Rest(120);
			check("public-address-stays", under && shown && c.Says.Contains("203.0.113.77") && c.Says.Contains("10.8.0.2") && !c.Says.Contains("192.168.1.24"), "under way " + under + ", shown " + shown + ": " + c.Says);
			c.View.Dispose();
		}
		finally
		{
			NetInfo.ForgetPublicIp();
			(NetFacts.Fake, NetworkView.Fake, NetInfo.Fake, NetworkView.Lasts) = (null, null, null, 600000);
		}
	}

	// ----- tech-4

	private static void Empty(Action<string, bool, string> check)
	{
		WidgetItem Again(WidgetItem i) => Widgets.Read(Widgets.Write(new WidgetBook { Items = { i } }))!.Items[0];   // (as after a start of the launcher)
		List<string> pinged = new List<string>();
		NetFacts.Fake = NetFacts.MadeUp;
		NetworkView.Fake = h =>
		{
			lock (pinged)
			{
				pinged.Add(h);
			}
			return Task.FromResult((h, 5, ""));
		};
		ServicesView.Fake = (() => new List<ServiceTable.Service>(), _ => { }, _ => null);
		try
		{
			Stand<NetworkView> c = new Stand<NetworkView>(Item("network", "M"));
			bool usual = c.View.Mine.SequenceEqual(new[] { "router", "8.8.8.8" });
			c.View.Keep(new List<string>());
			Rest(60);
			c.View.Dispose();
			Stand<NetworkView> d = new Stand<NetworkView>(Again(c.View.Item));
			lock (pinged)
			{
				pinged.Clear();
			}
			d.View.Refresh();
			Rest(80);
			check("ping-none", usual && d.View.Mine.Count == 0 && pinged.Count == 0, string.Join(" ", pinged) + " / " + string.Join(" ", d.View.Mine));
			d.View.Dispose();

			Stand<ServicesView> s = new Stand<ServicesView>(Item("services", "M"));
			int before = s.View.Mine.Count;
			foreach (string name in ServicesView.First)
			{
				s.View.Watch(name, false);
			}
			Stand<ServicesView> t = new Stand<ServicesView>(Again(s.View.Item));
			bool none = t.View.Mine.Count == 0 && t.Says.Contains("No services chosen");
			t.View.Watch("BITS", true);
			check("services-none", before == ServicesView.First.Length && none && t.View.Mine.SequenceEqual(new[] { "BITS" }), none + ": " + string.Join(" ", t.View.Mine));
			s.View.Dispose();
			t.View.Dispose();
			Rest(40);
		}
		finally
		{
			(NetFacts.Fake, NetworkView.Fake, ServicesView.Fake) = (null, null, null);
		}
	}

	// ----- tech-10

	private static void Services(Action<string, bool, string> check)
	{
		// Windows, and a list that remembers how each service starts until it is told to forget it
		Dictionary<string, string> truth = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Spooler"] = "Automatic", ["WSearch"] = "Automatic", ["W32Time"] = "By hand" }, kept = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		int lists = 0;
		ServicesView.Fake = (delegate
		{
			lists++;
			return truth.Select(t => new ServiceTable.Service(t.Key, t.Key, 1, 0u, kept.TryGetValue(t.Key, out string? had) ? had : kept[t.Key] = t.Value, "", "", "", 0)).ToList();
		}, delegate(IEnumerable<string> names)
		{
			foreach (string n in names.ToArray())
			{
				kept.Remove(n);
			}
		}, _ => (1, 0u));
		try
		{
			ServicesView.Booked -= 120000;
			List<string> one = new List<string> { "Spooler" }, two = new List<string> { "WSearch", "Later" };
			Watched[] a = ServicesView.Read(one), b = ServicesView.Read(two);
			bool first = a[0].Good == false && b[0].Good == false && !b[1].There;
			truth["Spooler"] = "Off";   // in services.msc, or by a policy
			truth["WSearch"] = "By hand";
			truth["Later"] = "Automatic";   // an installer
			ServicesView.Read(one);
			ServicesView.Read(two);
			int before = lists;
			ServicesView.Booked -= 61000;
			a = ServicesView.Read(one);   // (always the same card comes first)
			b = ServicesView.Read(two);
			check("services-start-changed", first && a[0] is { Start: "Off", Good: null }, a[0].Start);
			check("services-second-card", b[0] is { Start: "By hand", Good: null } && b[1] is { There: true, Good: false } && lists == before + 1, b[0].Start + ", there " + b[1].There + ", lists " + (lists - before));
		}
		finally
		{
			ServicesView.Fake = null;
			ServicesView.Booked -= 120000;
		}
	}

	// ----- tech-5

	private static void Tools(Action<string, bool, string> check)
	{
		string file = Path.Combine(Environment.SystemDirectory, "cmd.exe");   // (any file that is there: who signed it is a fake)
		string[] good = { "Microsoft Corporation", "Microsoft Windows", "Microsoft Windows Publisher" };
		string[] bad = { "", "Signed", "Not signed", "Sysinternals", "Contoso", "Microsoft Corporation, but the file was changed after it was signed", "Microsoft Windows Hardware Compatibility Publisher", "Microsoft Corporation Ltd" };
		check("tools-signed", good.All(s => SysTools.IsTheirs(file, _ => s)) && !bad.Any(s => SysTools.IsTheirs(file, _ => s)) && !SysTools.IsTheirs(@"C:\not there\procexp64.exe", _ => good[0]), string.Join(" | ", bad.Where(s => SysTools.IsTheirs(file, _ => s))));
		check("tools-signed-really", SysTools.IsTheirs(file, Signer.Of) && !SysTools.IsTheirs(Environment.ProcessPath!, Signer.Of), Signer.Of(file) + " / " + Signer.Of(Environment.ProcessPath!));
		// a link of the Store: what stands in it, and where it may lead
		static byte[] Link(uint tag, params string[] parts)
		{
			byte[] text = System.Text.Encoding.Unicode.GetBytes(string.Concat(parts.Select(p => p + "\0")));
			return BitConverter.GetBytes(tag).Concat(BitConverter.GetBytes((ushort)(text.Length + 4))).Concat(new byte[2]).Concat(BitConverter.GetBytes(3u)).Concat(text).ToArray();
		}
		string store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps") + "\\", own = store + @"Microsoft.SysinternalsSuite_2026.5.0.0_x64__8wekyb3d8bbwe\Tools\procexp64.exe";
		byte[] link = Link(0x8000001Bu, "Microsoft.SysinternalsSuite_8wekyb3d8bbwe", "Microsoft.SysinternalsSuite_8wekyb3d8bbwe!procexp", own, "0");
		check("tools-store-links", SysTools.Link(link) == own && SysTools.Link(Link(0xA000000Cu, "a", "b", own)) == null && SysTools.Link(link.AsSpan(0, 10)) == null && SysTools.Link(ReadOnlySpan<byte>.Empty) == null
			&& SysTools.IsPackage(own) && !SysTools.IsPackage(store + @"Contoso.Tools_1.0.0.0_x64__abcdefghjkmnp\procexp64.exe") && !SysTools.IsPackage(store + @"Microsoft.Sysinternals_1.0.0.0_x64__abcdefghjkmnp\procexp64.exe") && !SysTools.IsPackage(@"C:\Tools\WindowsApps\Microsoft.SysinternalsSuite_1_x64__8wekyb3d8bbwe\procexp64.exe") && !SysTools.IsPackage(store + @"Microsoft.SysinternalsSuite_1_x64__8wekyb3d8bbwe\..\..\..\Temp\procexp64.exe"), SysTools.Link(link) ?? "no link");
		// just before it is started
		string dll = Path.Combine(Environment.SystemDirectory, "version.dll"), drv = Path.Combine(Environment.SystemDirectory, "winspool.drv");
		int looked = 0, listed = 0;
		SysTools.Objection? Against(string at, bool rights, string tool, string part, bool guarded, IEnumerable<string> beside)
		{
			using SysTools.Held held = new SysTools.Held();
			return SysTools.Against("Process Explorer", at, rights, held, p =>
			{
				looked++;
				return p.Equals(file, StringComparison.OrdinalIgnoreCase) ? tool : part;
			}, delegate
			{
				listed++;
				return beside;
			}, _ => guarded, out _);
		}
		SysTools.Objection? Why(bool rights, string tool, string part, params string[] beside) => Against(file, rights, tool, part, false, beside);
		SysTools.Objection? odd = Why(true, good[0], "Not signed", dll), both = Why(true, good[0], "Not signed", dll, drv), gone = Why(true, good[0], "", @"C:\not there\x.dll"), off = Against(@"C:\not there\procexp64.exe", true, good[0], "", false, Array.Empty<string>());
		check("tools-before-start", Why(true, good[0], "") == null && Why(true, "Not signed", "") is { Key: null } no && no.Text.Contains("not signed by Microsoft any more") && Why(false, "Not signed", "") is { Key: null } && Why(true, good[0], good[1], dll) == null && odd is { Key: not null } && odd.Text.StartsWith("version.dll lies", StringComparison.Ordinal) && both is { Key: not null } && both.Text.StartsWith("version.dll and 1 other lie", StringComparison.Ordinal) && Why(false, good[0], "Not signed", dll) == null && gone is { Key: not null }, odd?.Text ?? "nothing said");
		check("tools-gone", off is { Key: null } && off.Text.Contains("not there any more") && !off.Text.Contains("signed"), off?.Text ?? "nothing said");
		// in a folder that is guarded nothing is looked at but the tool; in a large one only so many
		(looked, listed) = (0, 0);
		bool calm = Against(file, true, good[0], "", true, new[] { dll }) == null && looked == 1 && listed == 0;
		looked = 0;
		SysTools.Objection? many = Against(file, true, good[0], good[1], false, Enumerable.Repeat(dll, 4000));
		check("tools-few-looked-at", calm && many is { Key: not null } && looked == SysTools.MostParts + 1, "guarded " + calm + ", of 4000 looked at " + (looked - 1) + ": " + many?.Text.Split('\n')[0]);
		// the user's yes: for this, not for what comes later
		SysTools.Allow(odd!.Key!);
		check("tools-asked-once", Why(true, good[0], "Not signed", dll) == null && Why(true, good[0], "Not signed", dll, drv) != null && Why(true, good[0], "Not signed", drv) != null, "");
		check("tools-beside", new[] { "version.dll", "WINSPOOL.DRV", "a.exe.local", "A.exe.config" }.All(n => SysTools.Joins(@"C:\T\a.exe", @"C:\T\" + n)) && !new[] { "b.exe.local", "b.exe.config", "a.exe", "a.chm", "Eula.txt", "dll" }.Any(n => SysTools.Joins(@"C:\T\a.exe", @"C:\T\" + n)), "");
		// who may put something into a folder
		static bool Guarded(string rights)
		{
			System.Security.AccessControl.DirectorySecurity s = new System.Security.AccessControl.DirectorySecurity();
			s.SetSecurityDescriptorSddlForm(rights);
			return SysTools.Guarded(s);
		}
		const string admins = "O:BAG:BAD:(A;OICIID;FA;;;BA)(A;OICIID;FA;;;SY)(A;OICIID;0x1200a9;;;BU)";
		string system = Environment.SystemDirectory, programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), mine = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		Stopwatch t = Stopwatch.StartNew();
		bool really = SysTools.Guarded(system) && SysTools.Guarded(Path.GetDirectoryName(system)!) && SysTools.Guarded(programs) && !SysTools.Guarded(mine) && !SysTools.Guarded(@"C:\not there");
		double ms = t.Elapsed.TotalMilliseconds;
		check("tools-folder-rights", Guarded(admins) && Guarded(admins + "(A;OICIIO;GA;;;CO)") && !Guarded(admins + "(A;ID;0x1301bf;;;AU)") && !Guarded(admins + "(A;;LC;;;BU)") && !Guarded(admins + "(A;;GA;;;WD)") && !Guarded(admins.Replace("O:BA", "O:BU")) && really, "really " + really + ", five folders " + ms.ToString("0.0") + " ms");
		t.Restart();
		using (SysTools.Held held = new SysTools.Held())
		{
			SysTools.Objection? there = SysTools.Against("cmd", file, true, held, Signer.Fresh, SysTools.Parts, SysTools.Guarded, out string real);
			check("tools-in-system32", there == null && real.Equals(file, StringComparison.OrdinalIgnoreCase) && t.ElapsedMilliseconds < 1500, t.ElapsedMilliseconds + " ms" + (there == null ? "" : ": " + there.Text));
		}
	}

	// ----- with files that are there

	private static void OnDisk(Action<string, bool, string> check)
	{
		string folder = Path.Combine(_out, "on-disk"), tool = Path.Combine(folder, "tool.txt"), other = Path.Combine(folder, "other.txt"), link = Path.Combine(folder, "link.txt");
		Directory.CreateDirectory(folder);
		try
		{
			// a small text of Windows itself: a copy of it is signed by Microsoft as well (in a catalog, which knows it by its hash)
			byte[] signed = File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "NdfEventView.xml"));
			File.WriteAllBytes(tool, signed);
			File.WriteAllText(other, "abc");
			bool links = true;
			try
			{
				File.CreateSymbolicLink(link, tool);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)   // (not every account may)
			{
				links = false;
			}
			HashFiles(check, tool, other, links ? link : null);
			StartFiles(check, tool, other, links ? link : null);
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	private static bool Writable(string path)
	{
		try
		{
			new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete).Dispose();   // (opened, nothing is written)
			return true;
		}
		catch (IOException)
		{
			return false;
		}
	}

	private static void HashFiles(Action<string, bool, string> check, string tool, string other, string? link)
	{
		const string abc = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
		if (link != null)
		{
			HashJob l = new HashJob(link, "SHA-256");
			Hashes.Read(l);
			check("hash-through-a-link", l is { Trouble: "", Open: false } && l.Hex.Length == 64 && l.Size == new FileInfo(tool).Length, l.Size + " bytes, " + l.Trouble + l.Hex);
		}
		// it gets another name while it is read
		HashJob m = new HashJob(other, "SHA-256");
		int n = 0;
		try
		{
			Hashes.Read(m, delegate
			{
				if (n++ == 1)
				{
					File.Move(other, other + ".new");
				}
			});
		}
		catch (IOException ex)
		{
			m.Trouble = ex.GetType().Name;
		}
		File.Move(other + ".new", other);
		check("hash-renamed", m.Hex == abc && m.Trouble == "", m.Hex + m.Trouble);
		// another program has it open for writing, and its length and time do not change
		string clip = abc.Replace('b', 'c');
		HashView.Clip = () => clip;
		try
		{
			Stand<HashView> c = new Stand<HashView>(Item("hash", "L"));
			DataObject drop = new DataObject(DataFormats.FileDrop, new[] { other });
			bool Says(string what)
			{
				c.View.Take(drop);
				return Until(() => c.Says.Contains(what), 3000);
			}
			bool open, right;
			string says;
			using (new FileStream(other, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
			{
				open = Says("Still open for writing elsewhere") && !c.Says.Contains("clipboard") && c.Says.Contains("ba7816bf");
				says = c.Says;
				clip = abc;
				right = Says("The same as in the clipboard");   // (what is the same is finished)
				clip = abc.Replace('b', 'c');
			}
			bool closed = Says("Not the one in the clipboard");
			check("hash-open-for-writing", open && right && closed && Writable(other), "open " + open + " (" + says + "), the same " + right + ", closed " + closed);
			c.View.Dispose();
		}
		finally
		{
			HashView.Clip = null;
		}
	}

	private static void StartFiles(Action<string, bool, string> check, string tool, string other, string? link)
	{
		List<string> started = new List<string>(), said = new List<string>();
		string[] beside = Array.Empty<string>();
		bool answer = false, open = true;
		using ManualResetEventSlim go = new ManualResetEventSlim();
		ToolsView.Starts = delegate(string path, bool _)
		{
			open = Writable(path);
			lock (started)
			{
				started.Add(path);
			}
			go.Wait(5000);
		};
		SysinternalsView.PartsOf = _ => beside;
		SysinternalsView.Says = delegate(string text)
		{
			said.Add(text);
			return answer;
		};
		try
		{
			Stand<SysinternalsView> c = new Stand<SysinternalsView>(Item("sysinternals", "M"));
			int Started()
			{
				lock (started)
				{
					return started.Count;
				}
			}
			// three clicks: one start, and the file cannot be changed until it runs
			for (int i = 0; i < 3; i++)
			{
				c.View.Launch("Tool", tool, true);
			}
			bool word = c.Aside == "Starting\u2026", one = Until(() => Started() == 1);
			Rest(80);
			one &= Started() == 1 && !open && said.Count == 0;
			go.Set();
			bool free = Until(() => Writable(tool));
			Rest(40);
			check("tools-one-start", word && one && free, "said " + word + ", one " + one + ", could be written to " + open + ", free after it " + free + string.Join(" ", said));
			if (link != null)
			{
				c.View.Launch("Tool", link, true);
				check("tools-past-links", Until(() => Started() == 2) && started[1].Equals(tool, StringComparison.OrdinalIgnoreCase), string.Join(" ", started));
				Rest(40);
			}
			// something lies beside it that Microsoft has not signed
			int before = Started();
			beside = new[] { other };
			c.View.Launch("Tool", tool, true);
			bool no = Until(() => said.Count == 1) && c.Aside == "Checking\u2026";
			Rest(60);
			no &= Started() == before && Writable(other);
			answer = true;
			c.View.Launch("Tool", tool, true);
			bool yes = Until(() => Started() == before + 1) && said.Count == 2;
			Rest(60);
			c.View.Launch("Tool", tool, true);
			bool quiet = Until(() => Started() == before + 2) && said.Count == 2;
			Rest(60);
			check("tools-start-asks", no && yes && quiet && said[0].StartsWith("other.txt lies", StringComparison.Ordinal), "no " + no + ", yes " + yes + ", not again " + quiet + ": " + said[0]);
			// another file with the same name, length and time
			string was = Signer.Of(tool);
			DateTime time = File.GetLastWriteTimeUtc(tool);
			File.WriteAllText(tool, new string('x', (int)new FileInfo(tool).Length));
			File.SetLastWriteTimeUtc(tool, time);
			bool same = was == "Microsoft Windows" && Signer.Of(tool) == was && Signer.Fresh(tool) == "Not signed";
			before = Started();
			c.View.Launch("Tool", tool, true);
			bool refused = Until(() => said.Count == 3) && said[2].Contains("not signed by Microsoft any more");
			Rest(60);
			check("tools-swapped", same && refused && Started() == before, "remembered " + Signer.Of(tool) + ", really " + Signer.Fresh(tool) + ", refused " + refused);
			File.Delete(tool);
			c.View.Launch("Tool", tool, true);
			bool gone = Until(() => said.Count == 4) && said[3].Contains("not there any more");
			Rest(60);
			check("tools-start-gone", gone && Started() == before, said[^1]);
			c.View.Dispose();
		}
		finally
		{
			go.Set();
			(ToolsView.Starts, SysinternalsView.PartsOf, SysinternalsView.Says) = (null, null, null);
		}
	}

	// ----- tech-2

	private static void Recorder(Action<string, bool, string> check)
	{
		List<string> orders = new List<string>(), asked = new List<string>();
		bool answer = false, stays = false;
		TaskCompletionSource<int>? slow = null;
		Wpr.Fake = delegate(string order)
		{
			orders.Add(order);
			return slow?.Task ?? Task.FromResult(0);
		};
		AdkView.Says = delegate(string text)
		{
			asked.Add(text);
			if (stays)
			{
				Rest(120);   // (the question stands there, and the windows go on)
			}
			return answer;
		};
		try
		{
			_ = Wpr.End(false);
			orders.Clear();
			WidgetItem i = Item("adk", "S");
			Stand<AdkView> c = new Stand<AdkView>(i);
			_ = Wpr.Begin("CPU", false, true);
			ContextMenu m = new ContextMenu();
			c.View.Menu(m);
			string[] first = m.Items.OfType<MenuItem>().Take(2).Select(x => x.Header as string ?? "").ToArray();
			check("record-menu", first[0].StartsWith("Stop and save", StringComparison.Ordinal) && first[1].StartsWith("Throw", StringComparison.Ordinal), string.Join(" | ", first));
			// another size: built again in the same moment, nobody is asked
			c.View.Dispose();
			c = new Stand<AdkView>(i);
			Rest(60);
			bool quiet = asked.Count == 0;
			// two cards, one goes
			Stand<AdkView> second = new Stand<AdkView>(Item("adk", "M"));
			second.View.Dispose();
			Rest(60);
			quiet &= asked.Count == 0;
			// the last one goes: it goes on when the user says so, and is stopped and saved when he says that
			c.View.Dispose();
			Rest(60);
			bool keeps = asked.Count == 1 && asked[0].Contains("grows") && Wpr.State.Step == WprStep.Recording && orders.Count == 1;
			c = new Stand<AdkView>(i);
			answer = true;
			c.View.Dispose();
			Rest(60);
			check("record-card-gone", quiet && keeps && asked.Count == 2 && Wpr.State is { Step: WprStep.Idle, Saved: not null } && orders.Count == 2 && orders[1].StartsWith("-stop ", StringComparison.Ordinal), "quiet " + quiet + ", asked " + asked.Count + ", " + string.Join(" | ", orders));
			// the card goes while Windows still asks for the rights
			c = new Stand<AdkView>(i);
			slow = new TaskCompletionSource<int>();
			_ = Wpr.Begin("GPU", false, false);
			c.View.Dispose();
			Rest(60);
			bool waits = asked.Count == 2 && Wpr.State.Step == WprStep.Starting;
			TaskCompletionSource<int> began = slow;
			slow = null;
			began.SetResult(0);
			Rest(80);
			check("record-card-gone-early", waits && asked.Count == 3 && Wpr.State.Step == WprStep.Idle && orders.Last().StartsWith("-stop ", StringComparison.Ordinal), "waits " + waits + ", asked " + asked.Count + ", " + string.Join(" | ", orders));
			// nothing is recorded: nothing is asked
			c = new Stand<AdkView>(i);
			c.View.Dispose();
			Rest(60);
			check("record-nothing-to-ask", asked.Count == 3, "");
			// two cards go in the same moment: it is one recording, and one question
			c = new Stand<AdkView>(i);
			second = new Stand<AdkView>(Item("adk", "M"));
			_ = Wpr.Begin("CPU", false, false);
			(stays, answer) = (true, false);
			c.View.Dispose();
			second.View.Dispose();
			Rest(300);
			bool once = asked.Count == 4 && Wpr.State.Step == WprStep.Recording;
			c = new Stand<AdkView>(i);
			answer = true;
			c.View.Dispose();
			Rest(300);
			check("record-two-cards-gone", once && asked.Count == 5 && Wpr.State.Step == WprStep.Idle, "once " + once + ", asked " + asked.Count);
		}
		finally
		{
			if (Wpr.State.Step == WprStep.Recording)
			{
				_ = Wpr.End(false);
			}
			(Wpr.Fake, AdkView.Says) = (null, null);
		}
	}

	// ----- tech-6, tech-7

	private static void Hash(Action<string, bool, string> check)
	{
		const string abc = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
		DateTime was = new DateTime(2027, 1, 1, 9, 0, 0);
		string Of(params (long, DateTime)[] facts)
		{
			HashJob j = new HashJob("abc", "SHA-256");
			int n = 0;
			Hashes.Run(j, new MemoryStream("abc"u8.ToArray()), () => facts[Math.Min(n++, facts.Length - 1)]);
			return j.Hex + "/" + j.Trouble;
		}
		const string changed = "/The file changed while it was read";
		check("hash-still-written", Of((3L, was)) == abc + "/" && Of((3L, was), (5L, was.AddSeconds(1.0))) == changed && Of((3L, was), (3L, was.AddSeconds(1.0))) == changed && Of((2L, was)) == changed, Of((3L, was), (5L, was.AddSeconds(1.0))));
		string Other(int i) => abc.Substring(0, 60) + i.ToString("x4");
		string list = string.Join("\n", Enumerable.Range(0, 12).Select(i => Other(i) + "  file" + i + ".iso"));
		HashClip none = Hashes.Against(abc, list), one = Hashes.Against(abc, new string('.', 30000) + " " + Other(1)), right = Hashes.Against(abc, list + "\n" + abc.ToUpperInvariant() + "  mine.iso"), far = Hashes.Against(abc, new string('.', 400000) + "\n" + abc), kind = Hashes.Against(abc, "a9993e364706816aba3e25717850c26c9cd0d89d a\nb9993e364706816aba3e25717850c26c9cd0d89d b"), part = Hashes.Against(abc, abc + "00");
		check("hash-none-of-a-list", none is { Same: false, Others: 12 } && one is { Same: false, Others: 1 } && right.Same == true && far.Same == true && kind is { Same: null, Kind: "SHA-1" } && part is { Same: null, Kind: "" }, none + " " + one + " " + right + " " + far + " " + kind + " " + part);
	}

	// ----- tech-12

	private static void Clipboard_(Action<string, bool, string> check)
	{
		string file = Path.Combine(AppContext.BaseDirectory, "Win81Layer.runtimeconfig.json");   // (only read)
		string hex = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
		int ui = Environment.CurrentManagedThreadId, readers = 0, most = 0;
		bool here = false, sta = true;
		using ManualResetEventSlim go = new ManualResetEventSlim();
		HashView.Clip = delegate
		{
			here |= Environment.CurrentManagedThreadId == ui;
			sta &= Thread.CurrentThread.GetApartmentState() == ApartmentState.STA;
			most = Math.Max(most, Interlocked.Increment(ref readers));
			if (!here)
			{
				go.Wait(5000);
			}
			Interlocked.Decrement(ref readers);
			return "SHA256: " + hex;
		};
		try
		{
			Stand<HashView> c = new Stand<HashView>(Item("hash", "L")), d = new Stand<HashView>(Item("hash", "M"));
			DataObject drop = new DataObject(DataFormats.FileDrop, new[] { file });
			c.View.Take(drop);
			d.View.Take(drop);
			// the other program needs long: the hash stands there, and the windows go on
			bool meanwhile = Until(() => c.Says.Contains("Comparing") && d.Says.Contains("Comparing"), 3000);
			Stopwatch t = Stopwatch.StartNew();
			Rest(40);
			long rest = t.ElapsedMilliseconds;
			go.Set();
			bool same = Until(() => c.Says.Contains("The same as") && d.Says.Contains("The same as"), 3000);
			check("hash-clipboard-apart", !here && sta && most == 1 && meanwhile && same && rest < 400, "on the windows' thread " + here + ", at once " + most + ", meanwhile " + meanwhile + ", same " + same + ", " + rest + " ms: " + c.Says);
			c.View.Dispose();
			d.View.Dispose();
		}
		finally
		{
			go.Set();
			HashView.Clip = null;
		}
	}

	// ----- tech-8

	private static void FirstLook(Action<string, bool, string> check)
	{
		int asked = 0;
		HostCheck.Fake = (e =>
		{
			Interlocked.Increment(ref asked);
			return Task.FromResult(new HostState(true, 7, "", DateTime.Now));
		}, () => true);
		string had = SettingsStore.DiagnosticsOverride!.PanelGlass;
		SettingsStore.DiagnosticsOverride.PanelGlass = GlassBack.GlassId;
		GlassBack.QaScreen = static _ => null;   // (glass is on, and none is made)
		GlassBack.Reload();
		try
		{
			(double wide, double high) = Widgets.SizeOf("S", WidgetKind.Find("hosts"));
			WidgetWindow Stands()
			{
				WidgetWindow n = new WidgetWindow(Item("hosts", "S", "hosts", "glass.test"), WidgetTone.Of(StyleKind.Mac, true));
				// (a place of this test's own: which window lies there is asked of Windows, and another test may have put one of its own at the usual place)
				n.Put(new Rectangle(-9000 - Environment.ProcessId / 4 % 90 * 200, -12000, (int)wide, (int)high));
				n.Appear(false);
				((TechView)n.View).Live = true;
				n.View.Refresh();   // (as when it is built)
				n.View.Next(Environment.TickCount64);
				return n;
			}
			// (beyond the edge of the screens nothing is drawn, so a window whose card is still clear counts as seen there: another one lies
			// over it until its glass is made)
			WidgetWindow over = Stands(), w = Stands();
			Rest(100);
			bool waits = w.Waits && !w.Seen();
			List<long> turns = new List<long>();
			void Turn()
			{
				long now = Environment.TickCount64;
				w.Refresh(now, false);
				turns.Add(w.Due - now);
			}
			for (int i = 0; i < 4; i++)
			{
				Turn();
			}
			bool calm = turns.All(t => t >= 30000) && asked == 0;   // (nobody sees it: it is not woken for what it would show)
			w.Glass(null);   // (it is made: now the card comes)
			long soon = w.Due - Environment.TickCount64;
			over.Leave(false);
			Rest((int)Math.Max(0L, soon));   // (it is looked at then and not before: in the first moment the card is still clear)
			Turn();
			Until(() => asked == 1, 1000);
			bool came = asked == 1;
			w.Leave(false);
			// one whose glass never comes is no work that goes on for ever
			over = Stands();
			w = Stands();
			Rest(100);
			for (int i = 0; i < 70; i++)
			{
				Turn();
			}
			check("first-look-after-glass", waits && calm && soon <= 250 && came && turns[^1] >= 30000, "waits " + waits + ", looked at " + soon + " ms after its glass, asked " + asked + ", next turns " + string.Join(" ", turns.Take(7)) + " \u2026 " + turns[^1]);
			over.Leave(false);
			w.Leave(false);
		}
		finally
		{
			HostCheck.Fake = null;
			GlassBack.QaScreen = null;
			SettingsStore.DiagnosticsOverride.PanelGlass = had;
			GlassBack.Reload();
		}
	}

	// ----- tech-9

	private static void Log(Action<string, bool, string> check)
	{
		DateTime now = DateTime.Now;
		List<LogLine> log = new List<LogLine>();
		int looked = 0, open = 0, said = 0, searched = 0;
		void Write(int level, string source) => log.Add(new LogLine("System", source, 10, level, now.AddSeconds(log.Count - 20000), log.Count + 1));
		for (int i = 0; i < 10000; i++)
		{
			Write(i % 500 == 0 ? 2 : 4, i % 1000 == 0 ? "Disk" : "Service");
		}
		// as Windows does it: with a condition every event is looked at, without one only those that are taken
		IEnumerable<LogEvent> Newest(string of, string? which)
		{
			long number = which != null && which.Contains("[EventRecordID=", StringComparison.Ordinal) ? long.Parse(which.Split('=')[1].TrimEnd(']')) : 0L;
			searched += number > 0L ? 1 : 0;
			foreach (LogLine l in log.AsEnumerable().Reverse().ToArray())
			{
				looked++;
				if (which == null || (number > 0L ? l.Number == number : l.Level is 1 or 2))
				{
					open++;
					yield return new LogEvent(l, delegate { said++; return "what " + l.Number + "\r\n says"; }, delegate { open--; });
				}
			}
		}
		Func<string, string?, IEnumerable<LogEvent>> real = LogBook.Newest;
		LogBook.Newest = Newest;
		try
		{
			long last = 0L;
			List<LogLine> all = new List<LogLine>();
			Dictionary<LogLine, string> words = new Dictionary<LogLine, string>();
			string Turn()
			{
				(looked, said, searched) = (0, 0, 0);
				Dictionary<(string, string), LogEvent> held = new Dictionary<(string, string), LogEvent>();
				all = LogBook.Read("System", 720, false, ref last, all, held);
				words = LogBook.Says(all, words, held);
				foreach (LogEvent e in held.Values)
				{
					e.Close();
				}
				return looked + " looked at, " + all.Count + " errors, " + said + " asked for words, " + searched + " searched, " + open + " open";
			}
			string first = Turn();
			bool whole = all.Count == 20 && last == 10000L && said == 2 && searched == 0 && open == 0 && words.Values.All(w => w.StartsWith("what ", StringComparison.Ordinal) && w.EndsWith(" says", StringComparison.Ordinal) && !w.Contains('\n'));
			Write(4, "Service");
			Write(2, "Disk");
			Write(4, "Service");
			string next = Turn();
			check("log-only-the-new", whole && looked <= 5 && all.Count == 21 && last == 10003L && said == 1 && searched == 0 && open == 0 && words.Count == 2, first + " / " + next);
			string idle = Turn();
			bool quiet = looked == 1 && said == 0 && all.Count == 21;
			log.Clear();   // somebody clears it, and it begins again
			Write(2, "Disk");
			string cleared = Turn();
			check("log-cleared", quiet && all.Count == 1 && last == 1L && words.Single().Value == "what 1 says" && open == 0, idle + " / " + cleared);
		}
		finally
		{
			LogBook.Newest = real;
		}
	}

	// ----- tech-13

	private static void Disks(Action<string, bool, string> check)
	{
		int readers = 0;
		using ManualResetEventSlim go = new ManualResetEventSlim();
		DisksView.Forget();
		DisksView.Patience = 150;
		DisksView.Fake = delegate
		{
			Interlocked.Increment(ref readers);
			go.Wait(10000);
			return DiskFact.MadeUp("");
		};
		try
		{
			WidgetItem i = Item("disks", "M");
			Stand<DisksView> one = new Stand<DisksView>(i), two = new Stand<DisksView>(Item("disks", "L"));
			one.View.Refresh();
			two.View.Refresh();
			bool reading = one.Aside == "Reading\u2026" && Until(() => readers == 1);
			one.View.Dispose();   // built again while it hangs
			one = new Stand<DisksView>(i);
			Rest(250);
			one.View.Refresh();
			two.View.Refresh();
			Rest(40);
			bool told = one.Says.Contains("does not answer") && two.Says.Contains("does not answer") && readers == 1;
			string says = one.Says;
			go.Set();   // it comes after all
			bool came = Until(() => one.Says.Contains("Contoso NVMe") && two.Says.Contains("Contoso NVMe"), 2000) && one.Aside == "All healthy";
			check("disks-hang", reading && told && came && readers == 1, "reading " + reading + ", told " + told + " (" + says + "), came " + came + ", readers " + readers);
			two.View.Dispose();
			// they are known, and half an hour later the reading hangs
			Stand<DisksView> small = new Stand<DisksView>(Item("disks", "S"));
			small.View.Refresh();
			bool healthy = small.Says.Contains("All healthy");
			long now = Environment.TickCount64;
			small.View.Next(now);   // (the first one is at once)
			bool rests = small.View.Next(now) - now == 1800000;
			go.Reset();
			DisksView.Pass(1800000);
			small.View.Refresh();
			bool asks = Until(() => readers == 2) && small.Says.Contains("All healthy");
			long next = small.View.Next(Environment.TickCount64) - Environment.TickCount64;
			ContextMenu m = new ContextMenu();
			small.View.Menu(m);
			m.Items.OfType<MenuItem>().First(x => x.Header as string == "Read again").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
			Rest(40);
			bool still = small.Aside == "Still asking\u2026" && readers == 2;
			Rest((int)Math.Clamp(next, 0L, 2000L) + 20);
			small.View.Refresh();   // (its next turn)
			bool late = small.Says.Contains("Not up to date") && !small.Says.Contains("All healthy") && one.Aside == "Not up to date" && one.Says.Contains("Contoso NVMe") && readers == 2;
			says = small.Says;
			go.Set();
			bool good = Until(() => small.Says.Contains("All healthy") && one.Aside == "All healthy", 2000);
			check("disks-hang-later", healthy && rests && asks && next <= DisksView.Patience + 60 && still && late && good, "healthy " + healthy + ", rests " + rests + ", asks " + asks + ", next turn in " + next + " ms, still asking " + still + ", told " + late + " (" + says + "), came " + good);
			one.View.Dispose();
			small.View.Dispose();
		}
		finally
		{
			go.Set();
			Rest(40);
			DisksView.Forget();
			(DisksView.Fake, DisksView.Patience) = (null, 60000);
		}
	}

	// ----- what was changed in how Windows itself is asked

	private static void Really(Action<string, bool, string> check)
	{
		long last = 0L, whole, next;
		Dictionary<(string, string), LogEvent> open = new Dictionary<(string, string), LogEvent>();
		Stopwatch t = Stopwatch.StartNew();
		List<LogLine> all = LogBook.Read("System", 168, true, ref last, new List<LogLine>(), open);
		Dictionary<LogLine, string> words = LogBook.Says(all, new Dictionary<LogLine, string>(), open);
		long first = last, had = all.Count;
		whole = t.ElapsedMilliseconds;
		t.Restart();
		all = LogBook.Read("System", 168, true, ref last, all, open);
		next = t.ElapsedMilliseconds;
		foreach (LogEvent e in open.Values)
		{
			e.Close();
		}
		check("log-really", first > 0L && last >= first && all.Count >= had && (had == 0 || words.Values.Any(w => w.Length > 0)), had + " events, " + words.Values.Count(w => w.Length > 0) + " of " + words.Count + " with words, all of it " + whole + " ms, only the new " + next + " ms");
		t.Restart();
		List<DiskFact>? disks = Wait(Task.Run(DiskFact.Read));
		check("disks-really", disks is { Count: > 0 }, (disks?.Count ?? -1) + " disks, " + t.ElapsedMilliseconds + " ms");
		string links = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps");
		string? link = Directory.Exists(links) ? Directory.EnumerateFiles(links, "*.exe").FirstOrDefault(f => (File.GetAttributes(f) & FileAttributes.ReparsePoint) != 0) : null;
		check("tools-store-link-really", link == null || SysTools.Link(link) is string to && Path.IsPathFullyQualified(to) && to.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !SysTools.IsTheirs(link, _ => "Microsoft Corporation"), link == null ? "there is none" : Path.GetFileName(link));
	}

	// ----- tech-14

	private static void Clock(Action<string, bool, string> check)
	{
		Func<(DateTime, long)> real = PcFacts.Clock;
		try
		{
			PcFacts f = PcFacts.MadeUp("").AsRead();
			DateTime noon = new DateTime(2027, 1, 20, 12, 0, 0, DateTimeKind.Utc);
			const long hour = 3600000L;
			PcFacts.Clock = () => (noon.AddHours(-3.0), hour);   // the clock of the PC is three hours slow at the start
			string wrong = f.Text(DateTime.Now);
			PcFacts.Clock = () => (noon.AddHours(1.0), 2L * hour);   // an hour later Windows has put it right
			string right = f.Text(DateTime.Now);
			check("up-clock-corrected", wrong.Contains("up 1 h 0 min") && right.Contains("up 2 h 0 min") && right.Contains("Started: " + TechView.Exact(noon.AddHours(-1.0).ToLocalTime())), right.Split('\n').First(l => l.StartsWith("Started", StringComparison.Ordinal)));
		}
		finally
		{
			PcFacts.Clock = real;
		}
		// twelve hours are twelve hours, also in the nights in which the clock is set
		bool same = true;
		for (DateTime day = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc); day.Year < 2027; day = day.AddDays(1.0))
		{
			same &= TechView.Between(day.ToLocalTime(), day.AddHours(12.0).ToLocalTime()) == TimeSpan.FromHours(12.0);
		}
		WprState s = new WprState(WprStep.Recording, "CPU", true, false, new DateTime(2026, 7, 1, 10, 0, 0));
		check("spans-over-summer-time", same && Wpr.Of(Wpr.Line(s)) == s && Wpr.Line(s).EndsWith('Z') && Wpr.Of("CPU|1|0|" + s.Since!.Value.Ticks) == s, Wpr.Line(s));
	}

	// ----- the consoles (the second half of tech-1)

	private static void Consoles(Action<string, bool, string> check)
	{
		WidgetItem i = Item("consoles", "M");
		Stand<ConsolesView> c = new Stand<ConsolesView>(i);
		c.View.Refresh();
		c.View.Dispose();   // at once, before the folder was read
		Rest(150);
		Stand<ConsolesView> d = new Stand<ConsolesView>(i);
		d.View.Refresh();
		check("consoles-built-again", Until(() => d.Says.Contains("Registry"), 2000), d.Says);
		d.View.Dispose();
	}
}
