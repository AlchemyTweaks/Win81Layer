#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// The tests of "Starts by itself". Everything that changes something works on a PC that is only in memory, and once on a key of its own.
internal static partial class AutoDiagnostics
{
	// A whole PC in memory: its registry, files, tasks, services.
	internal sealed class Pc : IAutoHost
	{
		internal readonly RegBranch Top = new RegBranch("");

		internal readonly Dictionary<string, (AutoFile File, AutoSays Says, string Signer)> All = new Dictionary<string, (AutoFile, AutoSays, string)>(StringComparer.OrdinalIgnoreCase);

		internal readonly Dictionary<string, string> Links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), Words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // where a shortcut leads, and what it says there

		internal string? Whose;          // the window runs in the account of an administrator, and this is who sits in front of it

		internal bool High = true;       // it is read with an administrator's rights

		internal int NoFlush;            // what Windows answers when the registry is to be written to the disk

		internal Action? OnFlush;

		internal readonly HashSet<string> Closed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // keys Windows does not let us read

		internal readonly TskDiagnostics.Fake Book = new TskDiagnostics.Fake();

		internal readonly List<ServiceTable.Service> Own = new List<ServiceTable.Service>();

		internal readonly Dictionary<string, ServiceTable.Starts> Was = new Dictionary<string, ServiceTable.Starts>(StringComparer.OrdinalIgnoreCase);

		internal readonly List<AutoBinding> Ties = new List<AutoBinding>();

		internal readonly Dictionary<string, AutoCost> Measured = new Dictionary<string, AutoCost>(StringComparer.OrdinalIgnoreCase);

		internal int FailAt = -1, Applied, Slow, Verified;   // the change at which Windows refuses; ms a signature takes

		internal string? Breaks;                // what does not answer at all

		internal bool Rights = true;

		private readonly object _lock = new object();

		public string User => "S-1-5-21-1-2-3-1001";

		public string? Other => Whose;

		public bool Admin => High;

		public int Flush(string key)
		{
			OnFlush?.Invoke();
			return NoFlush;
		}

		internal RegBranch? Find(string key, bool make = false)
		{
			RegBranch b = Top;
			foreach (string part in key.Split('\\'))
			{
				RegBranch? next = b.Sub(part);
				if (next == null)
				{
					if (!make)
					{
						return null;
					}
					b.Subs.Add(next = new RegBranch(part));
				}
				b = next;
			}
			return b;
		}

		private bool Shut(string key, out int error)
		{
			error = Closed.Any(c => RegKeys.Below(key, c)) ? RegKeys.Denied : 0;
			return error != 0;
		}

		internal (string Key, int Ms) Nap;   // the next reading of this key takes so long

		public List<string> Names(string key, out int error)
		{
			List<string> all;
			lock (_lock)
			{
				if (Shut(key, out error))
				{
					return new List<string>();
				}
				RegBranch? b = Find(key);
				error = b == null ? RegKeys.Gone : 0;
				all = b?.Subs.Select(s => s.Name).ToList() ?? new List<string>();
			}
			if (Nap.Key == key)
			{
				int ms = Nap.Ms;
				Nap = default;
				Thread.Sleep(ms);   // (what it says is old by then)
			}
			return all;
		}

		public List<RegVal> Values(string key, out int error)
		{
			lock (_lock)
			{
				if (Shut(key, out error))
				{
					return new List<RegVal>();
				}
				RegBranch? b = Find(key);
				error = b == null ? RegKeys.Gone : 0;
				return b?.Values.ToList() ?? new List<RegVal>();
			}
		}

		public RegVal? Value(string key, string name, out int error)
		{
			lock (_lock)
			{
				if (Shut(key, out error))
				{
					return null;
				}
				RegVal? v = Find(key)?.Value(name);
				error = v == null ? RegKeys.Gone : 0;
				return v;
			}
		}

		public DateTime Written(string key) { lock (_lock) { return Find(key) != null ? new DateTime(2026, 11, 3, 18, 20, 0) : default; } }

		public RegBranch? Branch(string key, out string? wrong)
		{
			lock (_lock)
			{
				RegBranch? b = Find(key);
				wrong = b == null ? RegKeys.Why(RegKeys.Gone) : null;
				return b == null ? null : Copy(b);
			}
		}

		internal static RegBranch Copy(RegBranch b)
		{
			RegBranch c = new RegBranch(b.Name) { Guard = b.Guard };
			c.Values.AddRange(b.Values);
			c.Subs.AddRange(b.Subs.Select(Copy));
			return c;
		}

		internal int Drag;   // every change takes so long

		public int Apply(RegStep s)
		{
			if (Drag > 0)
			{
				Thread.Sleep(Drag);
			}
			lock (_lock)
			{
				if (!Rights && !s.Path.StartsWith("HKEY_CURRENT_USER", StringComparison.Ordinal))
				{
					return RegKeys.Denied;
				}
				if (Applied++ == FailAt)
				{
					return RegKeys.Denied;
				}
				if (s.Act == RegAct.Value)
				{
					RegBranch? at = Find(s.Path, make: s.Is != null);
					if (s.Is != null)
					{
						at!.Put(s.Is);
					}
					else
					{
						at?.Values.RemoveAll(v => v.Name.Equals(s.Name, StringComparison.OrdinalIgnoreCase));
					}
					return 0;
				}
				RegBranch above = Find(RegKeys.ParentOf(s.Path), make: s.HasKey)!;
				int was = above.Subs.FindIndex(x => x.Name.Equals(RegKeys.NameOf(s.Path), StringComparison.OrdinalIgnoreCase));
				if (was >= 0)
				{
					above.Subs.RemoveAt(was);
				}
				if (s.HasKey)
				{
					above.Subs.Add(Copy(s.IsBranch!));
				}
				return 0;
			}
		}

		internal readonly List<string> Erased = new List<string>();

		public string? Erase(string what, List<RegStep> steps)
		{
			Erased.Add(what);
			steps.ForEach(s => Apply(s));
			return null;
		}

		public AutoFile File(string path) { lock (_lock) { return All.TryGetValue(path, out (AutoFile File, AutoSays, string) f) ? f.File : default; } }

		public AutoSays Says(string path) => All.TryGetValue(path, out (AutoFile, AutoSays Says, string) f) ? f.Says : new AutoSays("", "", "");

		public string Signer(string path)
		{
			Interlocked.Increment(ref Verified);
			if (Slow > 0)
			{
				Thread.Sleep(Slow);
			}
			return All.TryGetValue(path, out (AutoFile, AutoSays, string Signer) f) ? f.Signer : "";
		}

		public string Sum(string path) => "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";

		public string Startup(bool everyone) => everyone ? @"C:\ProgramData\Startup" : @"C:\Users\Somebody\Startup";

		public List<string> Files(string folder, out string? wrong)
		{
			wrong = null;
			return All.Keys.Where(k => Path.GetDirectoryName(k)!.Equals(folder, StringComparison.OrdinalIgnoreCase)).ToList();
		}

		public (string File, string Arguments) Link(string shortcut) => (Links.GetValueOrDefault(shortcut, ""), Words.GetValueOrDefault(shortcut, ""));

		public string? Recycle(string file)
		{
			Erased.Add(file);
			All.Remove(file);
			return null;
		}

		public ITskHost Tasks => Breaks == "tasks" ? throw new InvalidOperationException("The task scheduler does not answer.") : Book;

		public Dictionary<string, bool> Switched() => TskBook.Before();

		public List<ServiceTable.Service> Services(bool drivers) { lock (_lock) { return Own.Where(s => s.Driver == drivers).ToList(); } }

		public Dictionary<string, ServiceTable.Starts> Started() { lock (_lock) { return new Dictionary<string, ServiceTable.Starts>(Was, StringComparer.OrdinalIgnoreCase); } }

		public string? Start(ServiceTable.Service s, ServiceTable.Starts to)
		{
			lock (_lock)
			{
				if (!Rights)
				{
					return new System.ComponentModel.Win32Exception(5).Message;
				}
				int at = Own.FindIndex(x => x.Book == s.Book);
				ServiceTable.Starts now = (ServiceTable.Starts)Array.IndexOf(ServiceTable.StartWords, Own[at].Start);
				if (Was.TryGetValue(s.Book, out ServiceTable.Starts first) && first == to)
				{
					Was.Remove(s.Book);
				}
				else
				{
					Was.TryAdd(s.Book, now);
				}
				for (; at < Own.Count; at++)   // (every copy of one that each user has starts like the one they are made from)
				{
					Own[at] = Own[at].Book == s.Book ? Own[at] with { Start = ServiceTable.StartWords[(int)to] } : Own[at];
				}
				return null;
			}
		}

		public List<AutoBinding> Bindings() => Breaks == "wmi" ? throw new InvalidOperationException("The service cannot be started.") : Ties.ToList();

		public string? Bind(AutoBinding b, bool on)
		{
			if (on)
			{
				Ties.Add(b);
			}
			else
			{
				Ties.RemoveAll(t => t.Filter == b.Filter && t.Consumer == b.Consumer);
			}
			return null;
		}

		public Dictionary<string, AutoCost> Costs() => Measured;

		// ---- what is on it

		internal void Put(string key, string name, string text, uint type = RegVal.Sz) => Find(key, make: true)!.Put(RegVal.Of(name, text, type));

		internal void Put(string key, string name, uint n) => Find(key, make: true)!.Put(RegVal.Of(name, n));

		internal void Put(string key, string name, params string[] lines) => Find(key, make: true)!.Put(RegVal.Of(name, lines));

		internal string Have(string path, string about, string company, string signer, int day = 1)
		{
			All[path] = (new AutoFile(true, new DateTime(2026, 10, day, 12, 0, 0), 1843200L), new AutoSays(about, company, "4.2.0.0"), signer);
			return path;
		}

		internal const string M = "HKEY_LOCAL_MACHINE", U = "HKEY_CURRENT_USER", Ms = "Microsoft Windows";

		internal Pc()
		{
			string win = AutoFiles.Windows, sys = AutoFiles.System, pf = @"C:\Program Files\";
			string Win(string file, string about) => Have(sys + "\\" + file, about, "Microsoft Corporation", Ms);
			foreach ((string file, string about) in new[] { ("userinit.exe", "Userinit Logon Application"), ("cmd.exe", "Windows Command Processor"), ("rundll32.exe", "Windows host process"), ("svchost.exe", "Host Process for Windows Services"), ("SecurityHealthSystray.exe", "Windows Security notification icon"), ("autochk.exe", "Auto Check Utility"), ("defrag.exe", "Disk Defragmenter"), ("usoclient.exe", "Update"), ("sc.exe", "Service Control"), ("credprovs.dll", "Credential Providers"), ("msv1_0.dll", "Microsoft Authentication Package v1.0"), ("scecli.dll", "Security Configuration Editor"), ("localspl.dll", "Local Spooler"), ("ntlanman.dll", "Microsoft Lan Manager"), ("mswsock.dll", "Sockets"), ("kernel32.dll", "Kernel"), ("SystemPropertiesPerformance.exe", "Change Computer Performance Settings"), ("audiosrv.dll", "Windows Audio Service"), ("shell32.dll", "Windows Shell Common Dll"), ("imaadp32.acm", "Sound codec"), (@"drivers\disk.sys", "PnP Disk Driver"), ("wbem\\scrcons.exe", "Event consumer"), ("unregmp2.exe", "Setup"), ("WindowsPowerShell\\v1.0\\powershell.exe", "Windows PowerShell") })
			{
				Win(file, about);
			}
			Have(win + @"\explorer.exe", "Windows Explorer", "Microsoft Corporation", Ms);
			string co = pf + @"Contoso\", fa = pf + @"Fabrikam\", no = pf + @"Northwind\";
			Have(co + @"Update\contosoupdate.exe", "Contoso Update", "Contoso Ltd.", "Contoso Ltd.", 4);
			Have(co + "chat.exe", "Contoso Chat", "Contoso Ltd.", "Contoso Ltd.", 12);
			Have(co + "menu.dll", "Contoso menu for Explorer", "Contoso Ltd.", "Contoso Ltd.", 12);
			Have(co + "hook.dll", "Contoso helper", "Contoso Ltd.", "Contoso Ltd.", 12);
			Have(fa + "sync.exe", "Keeps folders the same", "Fabrikam", "Fabrikam Inc.", 20);
			Have(fa + "backup.exe", "Nightly backup", "Fabrikam", "Fabrikam Inc.", 20);
			Have(fa + "overlay.dll", "Marks on synced files", "Fabrikam", "Fabrikam Inc.", 20);
			Have(fa + "service.exe", "Watches for changed files", "Fabrikam", "Fabrikam Inc.", 20);
			Have(fa + "word.dll", "Fabrikam for Word", "Fabrikam", "Fabrikam Inc.", 20);
			Have(no + "licence.exe", "Checks the licence", "Northwind", "Not signed", 7);
			Have(no + "helper.dll", "Northwind helper", "Northwind", "Northwind Traders, but the file was changed after it was signed", 7);
			Have(no + "print.dll", "Northwind printer", "Northwind", "Not signed", 7);
			Have(no + "login.dll", "Sign in with a Northwind card", "Northwind", "Northwind Traders", 7);
			Have(no + "filter.sys", "Northwind filter", "Northwind", "Microsoft Windows Hardware Compatibility Publisher", 7);
			Have(pf + @"Microsoft Office\teams.exe", "Microsoft Teams", "Microsoft Corporation", "Microsoft Corporation", 9);

			string run = AutoLook.Cv + @"\Run";
			Put(U + run, "Contoso Chat", "\"" + co + "chat.exe\" --hidden");
			Put(U + run, "Fabrikam Sync", fa + "sync.exe /start");
			Put(U + run, "Old Player", @"C:\Program Files\Gone\player.exe -tray");
			Put(U + AutoLook.Cv + @"\Explorer\StartupApproved\Run", "x", 0u);
			Find(U + AutoLook.Cv + @"\Explorer\StartupApproved\Run")!.Values.Clear();
			Find(U + AutoLook.Cv + @"\Explorer\StartupApproved\Run")!.Put(new RegVal("Fabrikam Sync", RegVal.Binary, new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }));
			Put(M + run, "SecurityHealth", @"%windir%\system32\SecurityHealthSystray.exe", RegVal.Expand);
			Put(M + run, "Teams", "\"" + pf + "Microsoft Office\\teams.exe\"");
			Put(M + AutoLook.Narrow + @"\Run", "Northwind Licence", no + "licence.exe");
			Put(M + AutoLook.Cv + @"\RunOnce", "!Finish setup", "rundll32.exe \"" + no + "helper.dll\",Finish", RegVal.Expand);
			Put(U + AutoLook.Cv + @"\Policies\Explorer\Run", "1", co + "chat.exe");
			Put(U + AutoLook.Nt + @"\Windows", "Load", @"cmd.exe /c echo hello");
			Put("HKEY_USERS\\S-1-5-21-9-9-9-1002" + run, "Contoso Chat", co + "chat.exe");
			Put("HKEY_USERS\\" + User + run, "Twice", co + "chat.exe");
			Have(@"C:\Users\Somebody\Startup\Notes.lnk", "", "", "");
			Links[@"C:\Users\Somebody\Startup\Notes.lnk"] = co + "chat.exe";
			Have(@"C:\ProgramData\Startup\start.cmd", "", "", "Not signed");
			string store = U + @"\SOFTWARE\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\Contoso.Music_8wekyb3d8bbwe\Start";
			Put(store, "State", 2u);
			Put(store, "UserEnabledStartupOnce", 1u);

			Book.All.Remove(@"\Fabrikam\Old report");

			void Service(string name, string title, string path, string about, ServiceTable.Starts start, string file, bool driver = false, string group = "", string company = "") => Own.Add(new ServiceTable.Service(name, title, 4, 900u, ServiceTable.StartWords[(int)start], group, path, about, 1, driver, company, file));
			Service("FabrikamWatch", "Fabrikam Watch", "\"" + fa + "service.exe\"", "Watches for changed files.", ServiceTable.Starts.Automatic, fa + "service.exe", company: "Fabrikam");
			Service("ContosoUpdate", "Contoso Update Service", "\"" + co + "Update\\contosoupdate.exe\" /svc", "Keeps Contoso programs up to date.", ServiceTable.Starts.Later, co + @"Update\contosoupdate.exe", company: "Contoso");
			Service("Audiosrv", "Windows Audio", sys + @"\svchost.exe -k LocalService -p", "Manages audio for Windows-based programs.", ServiceTable.Starts.Automatic, sys + @"\svchost.exe", group: "LocalService");
			Service("RpcSs", "Remote Procedure Call (RPC)", sys + @"\svchost.exe -k rpcss -p", "The RPCSS service is the Service Control Manager for COM and DCOM servers.", ServiceTable.Starts.Automatic, sys + @"\svchost.exe", group: "rpcss");
			Service("Quiet", "Quiet one", fa + "service.exe -q", "Starts on request.", ServiceTable.Starts.ByHand, fa + "service.exe");
			Put(M + @"\SYSTEM\CurrentControlSet\Services\Audiosrv\Parameters", "ServiceDll", @"%SystemRoot%\System32\Audiosrv.dll", RegVal.Expand);
			Service("disk", "Disk Driver", @"System32\drivers\disk.sys", "", ServiceTable.Starts.ByHand, sys + @"\drivers\disk.sys", driver: true, company: "Microsoft Corporation");
			Service("nwfilter", "Northwind Filter", @"\??\" + no + "filter.sys", "", ServiceTable.Starts.Automatic, no + "filter.sys", driver: true, company: "Northwind");

			void Class(string id, string name, string file, bool mine = false)
			{
				string at = (mine ? U : M) + @"\SOFTWARE\Classes\CLSID\" + id;
				Put(at, "", name);
				Put(at + @"\InprocServer32", "", file);
			}
			const string menu = "{11111111-1111-1111-1111-111111111111}", over = "{22222222-2222-2222-2222-222222222222}", hook = "{33333333-3333-3333-3333-333333333333}", card = "{44444444-4444-4444-4444-444444444444}", pass = "{60b78e88-ead8-445c-9cfd-0b87f74ea6cd}", word = "{55555555-5555-5555-5555-555555555555}", open = "{66666666-6666-6666-6666-666666666666}";
			Class(menu, "Contoso menu", co + "menu.dll");
			Class(over, "Fabrikam synced", fa + "overlay.dll");
			Class(hook, "Northwind hook", no + "helper.dll");
			Class(card, "Northwind card", no + "login.dll");
			Class(pass, "PasswordProvider", @"%SystemRoot%\system32\credprovs.dll");
			Class(word, "Fabrikam for Word", fa + "word.dll", mine: true);
			Class(open, "Open with", "shell32.dll");
			foreach (string of in new[] { "*", "Directory", "Folder" })
			{
				Put(M + @"\SOFTWARE\Classes\" + of + @"\shellex\ContextMenuHandlers\Contoso", "", menu);
			}
			Put(M + @"\SOFTWARE\Classes\*\shellex\ContextMenuHandlers\Open With", "", open);
			Put(M + AutoLook.Cv + @"\Explorer\ShellIconOverlayIdentifiers\ Fabrikam1", "", over);
			Put(M + AutoLook.Cv + @"\Explorer\ShellExecuteHooks", hook, "");
			Put(M + AutoLook.Cv + @"\Explorer\Browser Helper Objects\" + hook, "NoExplorer", 1u);

			string logon = M + AutoLook.Nt + @"\Winlogon";
			Put(logon, "Userinit", sys + @"\userinit.exe," + co + "hook.exe,");
			Put(logon, "Shell", "explorer.exe");
			Put(logon, "VmApplet", "SystemPropertiesPerformance.exe /pagefile");
			Put(M + AutoLook.Nt + @"\Windows", "AppInit_DLLs", @"C:\Contoso\hook.dll C:\Northwind\helper.dll");
			Have(@"C:\Contoso\hook.dll", "Contoso helper", "Contoso Ltd.", "Contoso Ltd.", 12);
			Have(@"C:\Northwind\helper.dll", "Northwind helper", "Northwind", "Not signed", 7);
			Put(M + AutoLook.Nt + @"\Windows", "LoadAppInit_DLLs", 1u);
			Put(M + AutoLook.Cv + @"\Authentication\Credential Providers\" + pass, "", "PasswordProvider");
			Put(M + AutoLook.Cv + @"\Authentication\Credential Providers\" + card, "", "Northwind card");
			Find(M + AutoLook.Cv + @"\Authentication\Credential Providers\" + card)!.Guard = new byte[] { 1, 2, 3 };
			Put(AutoLook.Control + @"\Lsa", "Authentication Packages", "msv1_0");
			Put(AutoLook.Control + @"\Lsa", "Notification Packages", "scecli", "nwpass");
			Put(AutoLook.Control + @"\Lsa", "Security Packages", "\"\"");

			string image = M + AutoLook.Nt + @"\Image File Execution Options\";
			Put(image + "taskmgr.exe", "Debugger", "\"" + co + "chat.exe\" /tasks");
			Put(image + "sethc.exe", "Debugger", "cmd.exe");
			Put(image + "ordinary.exe", "MitigationOptions", 1u);
			Put(M + AutoLook.Nt + @"\SilentProcessExit\chat.exe", "MonitorProcess", no + "licence.exe");
			Put(AutoLook.Manager + @"\AppCertDlls", "Northwind", no + "helper.dll");
			Put(U + @"\SOFTWARE\Microsoft\Command Processor", "AutoRun", "\"" + no + "licence.exe\"");

			Put(U + @"\SOFTWARE\Microsoft\Office\Word\Addins\Fabrikam.Word", "LoadBehavior", 3u);
			Put(U + @"\SOFTWARE\Microsoft\Office\Word\Addins\Fabrikam.Word", "FriendlyName", "Fabrikam for Word");
			Put(U + @"\SOFTWARE\Microsoft\Office\Word\Addins\Fabrikam.Word", "Description", "Opens and saves in the cloud");
			Put(U + @"\SOFTWARE\Classes\Fabrikam.Word\CLSID", "", word);
			Put(M + @"\SOFTWARE\Microsoft\Active Setup\Installed Components\{6BF52A52-394A-11d3-B153-00C04F79FAA6}", "StubPath", @"%SystemRoot%\system32\unregmp2.exe /FirstLogon", RegVal.Expand);
			Put(AutoLook.Control + @"\NetworkProvider\Order", "ProviderOrder", "LanmanWorkstation,Northwind");
			Put(M + @"\SYSTEM\CurrentControlSet\Services\LanmanWorkstation\NetworkProvider", "Name", "Microsoft Windows Network");
			Put(M + @"\SYSTEM\CurrentControlSet\Services\LanmanWorkstation\NetworkProvider", "ProviderPath", @"%SystemRoot%\System32\ntlanman.dll");
			Put(M + @"\SYSTEM\CurrentControlSet\Services\Northwind\NetworkProvider", "Name", "Northwind drives");
			Put(M + @"\SYSTEM\CurrentControlSet\Services\Northwind\NetworkProvider", "ProviderPath", no + "login.dll");
			byte[] packed = new byte[400];
			Encoding.Latin1.GetBytes(@"%SystemRoot%\system32\mswsock.dll").CopyTo(packed, 0);
			Find(M + @"\SYSTEM\CurrentControlSet\Services\WinSock2\Parameters\Protocol_Catalog9\Catalog_Entries64\000000000001", make: true)!.Put(new RegVal("PackedCatalogItem", RegVal.Binary, packed));
			Put(AutoLook.Control + @"\Print\Monitors\Local Port", "Driver", "localspl.dll");
			Put(AutoLook.Control + @"\Print\Monitors\Northwind Port", "Driver", no + "print.dll");
			Put(AutoLook.Control + @"\Print\Monitors\Northwind Port\Ports\NW1", "Speed", 9600u);
			Put(M + AutoLook.Nt + @"\Drivers32", "msacm.imaadpcm", "imaadp32.acm");
			Put(M + AutoLook.Nt + @"\Drivers32", "vidc.nwnd", no + "helper.dll");
			Put(AutoLook.Manager, "BootExecute", "autocheck autochk *", "nwclean");
			Put(AutoLook.Manager + @"\KnownDLLs", "kernel32", "kernel32.dll");
			Ties.Add(new AutoBinding { Space = @"root\subscription", Name = "Northwind watcher", Kind = "CommandLineEventConsumer", Query = "SELECT * FROM __InstanceModificationEvent WITHIN 60", Does = no + "licence.exe -w", File = no + "licence.exe", Filter = "__EventFilter.Name=\"NW\"", Consumer = "CommandLineEventConsumer.Name=\"NW\"", Values = { ("DeliverSynchronously", 11, "False") } });
			Measured[co + "chat.exe"] = new AutoCost(1.84, 48.0 * 1048576.0, new DateTime(2026, 12, 30));
			Measured[pf + @"Microsoft Office\teams.exe"] = new AutoCost(4.1, 210.0 * 1048576.0, new DateTime(2026, 12, 30));
		}

		internal string State()
		{
			StringBuilder b = new StringBuilder();
			void Of(RegBranch r, string at)
			{
				foreach (RegVal v in r.Values.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
				{
					b.Append(at).Append('|').Append(v.Name).Append('|').Append(v.Type).Append('|').AppendLine(Convert.ToHexString(v.Data));
				}
				static bool Some(RegBranch k) => k.Values.Count > 0 || k.Guard != null || k.Subs.Any(Some);
				foreach (RegBranch s in r.Subs.Where(Some).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
				{
					b.Append(at).Append('\\').Append(s.Name).AppendLine(s.Guard != null ? "!" + Convert.ToHexString(s.Guard) : "");
					Of(s, at + "\\" + s.Name);
				}
			}
			Of(Top, "");
			b.AppendLine(string.Join(",", Ties.Select(t => t.Name)));
			b.AppendLine(string.Join(",", Own.Select(s => s.Name + s.Start)));
			b.AppendLine(string.Join(",", Book.All.Values.Select(t => t.Name + (t.State == TskTask.Off))));
			return b.ToString();
		}
	}

	internal sealed class Memory : IAutoDisk
	{
		internal readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();

		internal bool Full;

		internal Func<bool, bool, string>? Places;

		internal Func<string, AutoSpot>? Spots;

		public string Where(bool everyone, bool mine) => Places?.Invoke(everyone, mine) ?? "";

		public AutoSpot Spot(string name) => Spots?.Invoke(name) ?? AutoSpot.Own;

		public Dictionary<string, byte[]> All(string end) { lock (Files) { return Files.Where(f => f.Key.EndsWith(end, StringComparison.Ordinal)).ToDictionary(f => f.Key, f => f.Value); } }

		public void Write(string name, byte[] data)
		{
			if (Full)
			{
				throw new IOException("There is not enough space on the disk.");
			}
			lock (Files) { Files[name] = data; }
		}

		public void Delete(string name) { lock (Files) { Files.Remove(name); } }
	}

	private static List<AutoItem> Read(Pc pc, AutoBook book, out List<string> unread, AutoWhere? only = null)
	{
		unread = new List<string>();
		List<AutoItem> all = new List<AutoItem>();
		List<AutoKept> kept = book.All();
		foreach (AutoPlace p in AutoPlace.All.Where(p => only == null || p.Where == only))
		{
			AutoLook l = new AutoLook(pc, p.Where, default);
			p.Read(l);
			all.AddRange(book.Merge(p.Where, l.Found, kept, book.Last(), l.Unread.Count == 0));
			unread.AddRange(l.Unread);
		}
		return all;
	}

	private static List<AutoItem> Read(Pc pc, AutoBook book) => Read(pc, book, out _);

	internal static void Run(AppsDiagnostics.Test t)
	{
		TskBook.QaKept = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
		Commands(t);
		Places(t);
		Switching(t);
		Trouble(t);
		Store(t);
		Saved(t);
		OneKey(t);
		Once(t);
		Window(t);
		Again(t);
		Real(t);
		Looks(t);
	}

	// ---- reading

	private static void Commands(AppsDiagnostics.Test t)
	{
		Pc pc = new Pc();
		string sys = AutoFiles.System;
		pc.Put(Pc.M + AutoLook.Cv + @"\App Paths\said.exe", "", @"C:\Program Files\Contoso\chat.exe");
		List<string> wrong = new List<string>();
		foreach ((string command, string file, string host, bool vague) in new[]
		{
			("\"C:\\Program Files\\Contoso\\chat.exe\" --hidden", @"C:\Program Files\Contoso\chat.exe", "", false),
			(@"C:\Program Files\Fabrikam\sync.exe /start", @"C:\Program Files\Fabrikam\sync.exe", "", false),
			(@"C:\Program Files\Gone\player.exe -tray", @"C:\Program Files\Gone\player.exe", "", false),
			(@"%windir%\system32\SecurityHealthSystray.exe", sys + @"\SecurityHealthSystray.exe", "", false),
			("rundll32.exe \"C:\\Program Files\\Northwind\\helper.dll\",Finish", @"C:\Program Files\Northwind\helper.dll", "rundll32.exe", false),
			("rundll32 shell32.dll,Control_RunDLL x", sys + @"\shell32.dll", "rundll32.exe", false),
			(@"cmd.exe /c echo hello", sys + @"\cmd.exe", "cmd.exe", true),
			("cmd /c \"\"C:\\Program Files\\Contoso\\chat.exe\" -x\"", @"C:\Program Files\Contoso\chat.exe", "cmd.exe", false),
			("powershell.exe -w hidden -enc AAAA", sys + @"\WindowsPowerShell\v1.0\powershell.exe", "powershell.exe", true),
			("powershell.exe -ExecutionPolicy Bypass -File \"C:\\x y\\z.ps1\" -a", @"C:\x y\z.ps1", "powershell.exe", false),
			("mshta.exe javascript:alert(1)", "", "mshta.exe", true),
			("rundll32.exe /d shell32.dll,Start", sys + @"\shell32.dll", "rundll32.exe", false),
			("nowhere.exe -x", "", "", false),
			("said.exe -x", @"C:\Program Files\Contoso\chat.exe", "", false),
			("powershell.exe -File x.ps1", sys + @"\WindowsPowerShell\v1.0\powershell.exe", "powershell.exe", true),
			("explorer.exe", AutoFiles.Windows + @"\explorer.exe", "", false),
			(@"\SystemRoot\System32\drivers\disk.sys", sys + @"\drivers\disk.sys", "", false),
			("", "", "", false), ("\"", "", "", false), ("   ", "", "", false)
		})
		{
			(string f, string h, bool v) = AutoFiles.Of(command, false, pc);
			if (!f.Equals(file, StringComparison.OrdinalIgnoreCase) || !h.Equals(host, StringComparison.OrdinalIgnoreCase) || v != vague)
			{
				wrong.Add(command + " => " + f + " / " + h + " / " + v);
			}
		}
		t.Check("a command says which file it runs", wrong.Count == 0, string.Join(" | ", wrong));

		wrong.Clear();
		foreach ((string list, string between) in new[] { (@"C:\a\userinit.exe,C:\b c\x.exe,", ","), ("one.dll two.dll,three.dll", ", "), ("\"C:\\a b\\one.dll\" two.dll", ", "), ("only", ","), ("LanmanWorkstation,Northwind", ",") })
		{
			RegVal v = RegVal.Of("n", list, RegVal.Expand);
			foreach (string one in AutoLines.Of(v, between))
			{
				RegVal? less = AutoLines.Without(v, one, between, out int at);
				if (less == null || AutoLines.Of(less, between).Contains(one) || !AutoLines.Of(AutoLines.With(less, one, between, at), between).SequenceEqual(AutoLines.Of(v, between)) || less.Type != v.Type)
				{
					wrong.Add(list + " without " + one + " => " + (less == null ? "nothing" : RegText.Str(less.Data)));
				}
			}
		}
		t.Check("one entry leaves a list and finds its place again", wrong.Count == 0, string.Join(" | ", wrong));

		AutoSign[] s = new[] { "Microsoft Windows", "Microsoft Corporation", "Microsoft Windows Hardware Compatibility Publisher", "Not signed", "Contoso, but the file was changed after it was signed", "the signer is not known to Windows", "", "Signed" }.Select(AutoSign.Parse).ToArray();
		t.Check("whose signature counts as Windows'", s[0].OfWindows && !s[1].OfWindows && !s[2].OfWindows && s[3].State == AutoState.Not && s[4] is { State: AutoState.Wrong, Who: "Contoso", OfWindows: false } && s[5].State == AutoState.Wrong && s[6].State == AutoState.Unknown && s[7].State == AutoState.Signed, string.Join(" | ", s.Select(x => x.State + " " + x.Who + " " + x.Says)));
		t.Check("a wrong signature of Windows is not Windows", !AutoSign.Parse("Microsoft Windows, but the signature was taken back").OfWindows);

		Dictionary<string, AutoCost> costs = new Dictionary<string, AutoCost>(StringComparer.OrdinalIgnoreCase);
		AutoReal.Costs("<?xml version=\"1.0\"?><StartupData><Process Name=\"C:\\a\\b.exe\" PID=\"1\"><CommandLine>x</CommandLine><DiskUsage Units=\"bytes\">2097152</DiskUsage><CpuUsage Units=\"us\">1500000</CpuUsage></Process><Process Name=\"C:\\a\\b.exe\" PID=\"2\"><CpuUsage Units=\"us\">300000</CpuUsage></Process><Process Name=\"x\"/></StartupData>", new DateTime(2026, 12, 1), costs);
		AutoReal.Costs("no xml", default, costs);
		t.Check("what Windows measured at a sign-in", costs.Count == 1 && Math.Abs(costs[@"c:\A\b.exe"].Seconds - 1.8) < 1e-9 && costs[@"c:\a\b.exe"].Read == 2097152.0, costs.Count.ToString());
	}

	private static void Places(AppsDiagnostics.Test t)
	{
		Pc pc = new Pc();
		AutoBook book = new AutoBook(pc, new Memory());
		List<AutoItem> all = Read(pc, book, out List<string> unread);
		t.Check("every place has something, and nothing twice", AutoPlace.All.All(p => all.Any(i => i.Where == p.Where)) && all.Select(i => i.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() == all.Count && unread.Count == 0, all.Count + " entries; without: " + string.Join(", ", AutoPlace.All.Where(p => all.All(i => i.Where != p.Where)).Select(p => p.Where)) + " | " + string.Join(", ", all.GroupBy(i => i.Key).Where(g => g.Count() > 1).Select(g => g.Key)) + " | " + string.Join(", ", unread));
		string[] named = all.Select(i => i.Where + " " + i.Name).ToArray();
		string[] wanted = { "SignIn Contoso Chat", "SignIn Fabrikam Sync", "SignIn SecurityHealth", "SignIn Northwind Licence", "SignIn Finish setup", "SignIn Notes", "SignIn start", "Explorer Contoso", "Explorer Fabrikam1", "Logon userinit", "Logon hook.dll", "Logon nwpass", "Instead taskmgr.exe", "Instead chat.exe", "Office Fabrikam for Word", "Network Northwind drives", "Printing Northwind Port", "Wmi Northwind watcher", "Known kernel32.dll" };
		t.Check("the names", wanted.All(named.Contains), "missing: " + string.Join(", ", wanted.Except(named)));
		t.Check("the same user is not read twice", all.All(i => i.Name != "Twice") && all.Count(i => i.Where == AutoWhere.SignIn && i.Name == "Contoso Chat") == 2, "");
		t.Check("one line for one library in several menus", all.Count(i => i.Where == AutoWhere.Explorer && i.Name == "Contoso") == 1 && all.First(i => i.Where == AutoWhere.Explorer && i.Name == "Contoso").More.Count == 2);
		t.Check("what is off already is off", !all.First(i => i.Name == "Fabrikam Sync").On && all.First(i => i.Name == "Contoso Chat").On);
		t.Check("services on request are not in it, a service shows its library", all.All(i => i.Name != "Quiet one") && all.First(i => i.Name == "Windows Audio").File.EndsWith("audiosrv.dll", StringComparison.OrdinalIgnoreCase), all.First(i => i.Name == "Windows Audio").File);
		string[] open = all.Where(i => i.Locked == null && i.IfWindows == null).Where(i => i.Where == AutoWhere.Known || i.Place.EndsWith("Lsa", StringComparison.Ordinal) || i.Name is "userinit" or "explorer" or "autochk" or "Remote Procedure Call (RPC)").Select(i => i.Name).ToArray();
		t.Check("what Windows cannot be without is locked, and says why", open.Length == 0 && all.Where(i => i.Locked != null).All(i => i.Locked!.EndsWith('.')), string.Join(", ", open));
		t.Check("the ways to sign in of Windows are locked", all.Count(i => i.Name == "PasswordProvider") == 1 && all.First(i => i.Name == "PasswordProvider").Locked != null && all.First(i => i.Name == "Northwind card").Locked == null);

		// A place that is closed or broken takes nothing away from the others.
		pc.Closed.Add(AutoLook.Machine + AutoLook.Cv + @"\Run");
		List<AutoItem> less = Read(pc, book, out unread, AutoWhere.SignIn);
		t.Check("a key that is closed is said, and the rest is there", unread.Count == 1 && unread[0].Contains("rights") && less.Any(i => i.Name == "Contoso Chat") && less.All(i => i.Name != "Teams"), string.Join(" | ", unread));
		pc.Closed.Clear();
		int looked = pc.Applied;
		t.Check("reading changes nothing", looked == 0);
	}

	// ---- switching

	private static void Switching(AppsDiagnostics.Test t)
	{
		Pc pc = new Pc();
		Memory disk = new Memory();
		AutoBook book = new AutoBook(pc, disk);
		string before = pc.State();
		List<string> wrong = new List<string>();
		int tried = 0;
		foreach (AutoItem i in Read(pc, book).Where(i => Free(pc, i) && i.How != AutoHow.None && i.Id != pc.Book.Denied).ToList())
		{
			// (a task or service of Windows' own book: only the two states)
			tried++;
			bool was = i.On;
			AutoBook.Answer a = book.Set(i, !was);
			List<AutoItem> then = Read(pc, new AutoBook(pc, disk), out _, i.Where);
			AutoItem? now = then.FirstOrDefault(x => x.Id.Equals(i.Id, StringComparison.OrdinalIgnoreCase));
			string changed = pc.State();
			if (a.Wrong != null || a.Conflict != null || now == null || now.On == was || changed == before || i.How is not (AutoHow.Task or AutoHow.Service) && (now.Kept == null || disk.Files.Count != 1))
			{
				wrong.Add(i.Key + ": " + (a.Wrong ?? a.Conflict ?? (now == null ? "gone from the list" : "on " + now.On + ", kept " + (now.Kept != null))));
				continue;
			}
			AutoBook.Answer b = new AutoBook(pc, disk).Set(now, was);
			string after = pc.State();
			if (b.Wrong != null || b.Conflict != null || after != before || disk.Files.Count != 0)
			{
				wrong.Add(i.Key + " back: " + (b.Wrong ?? b.Conflict ?? (after == before ? "a copy stays" : "not the same: " + string.Join(" ", after.Split('\n').Except(before.Split('\n')).Concat(before.Split('\n').Except(after.Split('\n'))).Take(3)))));
				break;
			}
		}
		t.Check("off and back again, the same to the letter", wrong.Count == 0 && tried > 35, tried + " tried | " + string.Join(" | ", wrong));
	}

	private static void Trouble(AppsDiagnostics.Test t)
	{
		List<string> wrong = new List<string>();
		foreach (bool back in new[] { false, true })
		{
			foreach (string key in Read(new Pc(), new AutoBook(new Pc(), new Memory())).Where(i => Free(new Pc(), i) && i.How is AutoHow.Away or AutoHow.Flag or AutoHow.Line).Select(i => i.Key))
			{
				for (int at = 0; at < 4; at++)
				{
					Pc pc = new Pc();
					Memory disk = new Memory();
					AutoBook book = new AutoBook(pc, disk);
					AutoItem i = Read(pc, book).First(x => x.Key == key);
					bool was = i.On;
					if (back)
					{
						book.Set(i, !was);
						i = Read(pc, book).First(x => x.Key == key);
					}
					string before = pc.State();
					int copies = disk.Files.Count;
					(pc.Applied, pc.FailAt) = (0, at);
					AutoBook.Answer a = book.Set(i, !i.On);
					if (a.Wrong == null)
					{
						break;   // (it has no step as late as that)
					}
					if (pc.State() != before || disk.Files.Count != copies || !AutoBook.NeedsRights(a.Wrong))
					{
						wrong.Add(key + " at " + at + (back ? " back" : ""));
					}
				}
			}
		}
		t.Check("what Windows refuses half way is as it was", wrong.Count == 0, string.Join(" | ", wrong.Take(5)));

		Pc p = new Pc();
		Memory d = new Memory { Full = true };
		AutoBook b = new AutoBook(p, d);
		string first = p.State();
		AutoBook.Answer no = b.Set(Read(p, b).First(i => i.Name == "taskmgr.exe"), false);
		t.Check("nothing is changed that could not be written down", no.Wrong!.Contains("nothing was changed") && p.State() == first, no.Wrong ?? "");
		d.Full = false;

		// Something else stands there when it comes back.
		b.Set(Read(p, b).First(i => i.Name == "taskmgr.exe"), false);
		p.Put(AutoLook.Machine + AutoLook.Nt + @"\Image File Execution Options\taskmgr.exe", "Debugger", "other.exe");
		List<AutoItem> two = Read(p, b, out _, AutoWhere.Instead);
		AutoItem again = two.First(i => i.Name == "taskmgr.exe");
		t.Check("it came back by itself, and that is said", again is { On: true, Mine: false } && again.Returned != default && AutoWords.Facts(again, AutoSign.None).Any(f => f.Contains("come back by itself")), two.Count(i => i.Name == "taskmgr.exe").ToString());
		AutoBook.Answer clash = b.Set(b.All()[0].Item, true);
		t.Check("what stands in its place is not overwritten without a question", clash.Conflict != null && clash.Wrong == null && RegText.Str(p.Value(again.Place, "Debugger", out _)!.Data) == "other.exe" && d.Files.Count == 1, clash.ToString());
		b.Set(again, false);
		t.Check("switched off again there is one copy, of the newer one", d.Files.Count == 1 && b.All()[0].Item.Command == "other.exe", string.Join(", ", b.All().Select(k => k.Item.Command)));

		// A list that somebody has changed since.
		AutoItem line = Read(p, b).First(i => i.Name == "nwclean");
		b.Set(line, false);
		p.Put(AutoLook.Manager, "BootExecute", "autocheck autochk *", "another");
		AutoBook.Answer into = b.Set(Read(p, b).First(i => i.Name == "nwclean"), true);
		t.Check("an entry goes back into a list that has changed", into is { Wrong: null, Conflict: null } && into.Note != null && string.Join("/", RegText.Lines(p.Value(AutoLook.Manager, "BootExecute", out _)!.Data)) == "autocheck autochk */nwclean/another", string.Join("/", RegText.Lines(p.Value(AutoLook.Manager, "BootExecute", out _)!.Data)));

		p.Rights = false;
		AutoBook.Answer none = b.Set(Read(p, b).First(i => i.Name == "Teams"), false), mine = b.Set(Read(p, b).First(i => i.Name == "Contoso Chat"), false), service = b.Set(Read(p, b).First(i => i.Name == "Fabrikam Watch"), false);
		t.Check("without administrator rights: the user's own can be switched, the others say what they need", AutoBook.NeedsRights(none.Wrong) && mine.Wrong == null && AutoBook.NeedsRights(service.Wrong), none + " " + mine + " " + service);
	}

	private static void Store(AppsDiagnostics.Test t)
	{
		Pc p = new Pc();
		Memory d = new Memory();
		AutoBook b = new AutoBook(p, d);
		b.Set(Read(p, b).First(i => i.Name == "Northwind Port"), false);
		byte[] good = d.Files.Values.First();
		byte[] bad = (byte[])good.Clone();
		bad[^3] ^= 1;
		(d.Files["broken.off"], d.Files["short.off"], d.Files["empty.off"]) = (bad, good.Take(40).ToArray(), Array.Empty<byte>());
		int n = b.All().Count;
		t.Check("a damaged copy is said and stays where it is", n == 1 && b.Broken == 3 && d.Files.Count == 4, n + " good, " + b.Broken + " broken");
		foreach (string f in new[] { "broken.off", "short.off", "empty.off" })
		{
			d.Files.Remove(f);
		}

		AutoItem gone = Read(p, b).First(i => i.Name == "Northwind Port");
		t.Check("only what is off can go for good", b.Erase(Read(p, b).First(i => i.Name == "Contoso Chat")) != null && gone.Erasable && b.Erase(gone) == null && d.Files.Count == 0 && Read(p, b).All(i => i.Name != "Northwind Port"));
		b.Set(Read(p, b).First(i => i.Name == "Contoso Chat"), false);
		string? wrong = b.Erase(Read(p, b).First(i => i.Name == "Contoso Chat" && !i.On));
		t.Check("an entry of a list of Windows goes through the registry editor", wrong == null && p.Erased.Count == 1 && p.Value(Pc.U + AutoLook.Cv + @"\Run", "Contoso Chat", out _) == null && d.Files.Count == 0, wrong ?? p.Erased.Count.ToString());
		b.Set(Read(p, b).First(i => i.Name == "Notes"), false);
		b.Erase(Read(p, b).First(i => i.Name == "Notes"));
		t.Check("a shortcut goes to the Recycle Bin", p.Erased.Contains(@"C:\Users\Somebody\Startup\Notes.lnk") && Read(p, b).All(i => i.Name != "Notes"), string.Join(", ", p.Erased));
		AutoItem driver = Read(p, b).First(i => i.Name == "Northwind Filter");
		b.Set(driver, false);
		t.Check("a driver is not deleted here", b.Erase(Read(p, b).First(i => i.Name == "Northwind Filter")) != null);

		// The real folder of the copies, with one file.
		string folder = Path.Combine(t.Out, "store");
		AutoDisk disk = new AutoDisk(folder);
		AutoBook real = new AutoBook(p, disk);
		string before = p.State();
		real.Set(Read(p, real).First(i => i.Name == "sethc.exe"), false);
		bool one = Directory.GetFiles(folder).Length == 1;
		AutoBook.Answer back = new AutoBook(p, new AutoDisk(folder)).Set(Read(p, real).First(i => i.Name == "sethc.exe"), true);
		t.Check("the copy on the disk", one && back.Wrong == null && p.State() == before && Directory.GetFiles(folder).Length == 0, back.ToString());
		Directory.Delete(folder);
	}

	private static void Saved(AppsDiagnostics.Test t)
	{
		Pc p = new Pc();
		Memory d = new Memory();
		AutoBook b = new AutoBook(p, d);
		b.Save(Read(p, b));
		t.Check("nothing has changed since the saved state", Read(p, b).All(i => !i.News && !i.Changed && !i.Gone), string.Join(", ", Read(p, b).Where(i => i.News || i.Changed || i.Gone).Select(i => i.Key)));
		p.Put(Pc.U + AutoLook.Cv + @"\Run", "Newcomer", @"C:\x.exe");
		p.Put(Pc.U + AutoLook.Cv + @"\Run", "Old Player", @"C:\other.exe");
		p.Apply(RegStep.Value(Pc.M + AutoLook.Cv + @"\Run", "Teams", null));
		List<AutoItem> now = Read(p, b);
		t.Check("what has come, changed and gone", now.Single(i => i.News).Name == "Newcomer" && now.Single(i => i.Changed).Name == "Old Player" && now.Single(i => i.Gone).Name == "Teams" && now.Single(i => i.Changed).Was.Contains("Gone"), string.Join(", ", now.Where(i => i.News || i.Changed || i.Gone).Select(i => i.Name)));
		string csv = AutoWords.Table(now.Select(i => AutoWords.Row(i, AutoSign.Of(p, i.File), p.Says(i.File))), true), text = AutoWords.Table(now.Select(i => AutoWords.Row(i, AutoSign.Later, new AutoSays("", "", ""))), false);
		t.Check("as a table", csv.Split("\r\n").Length == now.Count + 2 && csv.Contains("\"\"\"C:\\Program Files\\Contoso\\chat.exe\"\" --hidden\"") && text.Split("\r\n").All(l => l.Length == 0 || l.Split('\t').Length == AutoWords.Heads.Length), csv.Split("\r\n")[1]);
	}

	// The one that really writes: a key of its own, with what is hard to keep: kinds, keys below it, a value without a name.
	private static void OneKey(AppsDiagnostics.Test t)
	{
		string top = @"HKEY_CURRENT_USER\Software\Win81Layer-AutoTest-" + Guid.NewGuid().ToString("N");
		try
		{
			AutoReal h = new AutoReal(top);
			string print = AutoLook.Control + @"\Print\Monitors\Test Port", run = Pc.U + AutoLook.Cv + @"\Run", once = Pc.U + AutoLook.Cv + @"\RunOnce";
			RegVal odd = new RegVal("odd", 0x1234u, new byte[] { 1, 2, 3 });
			foreach ((string key, RegVal v) in new[] { (print, RegVal.Of("Driver", "none.dll")), (print + @"\Ports\A", RegVal.Of("", "unnamed", RegVal.Expand)), (print + @"\Ports\A", odd), (run, RegVal.Of("Test", "\"C:\\none.exe\" %x%", RegVal.Expand)), (once, RegVal.Of("Test once", "C:\\none.exe", RegVal.Expand)) })
			{
				int e = h.Apply(RegStep.Value(key, v.Name, v));
				if (e != 0)
				{
					t.Check("the test's own key", false, RegKeys.Why(e));
					return;
				}
			}
			RegBranch before = RegKeys.Branch(top, new List<string>(), out _)!;
			Memory d = new Memory();
			AutoBook b = new AutoBook(h, d);
			List<string> said = new List<string>();
			List<AutoItem> Now(AutoWhere w)
			{
				AutoLook l = new AutoLook(h, w, default);
				AutoPlace.Of(w).Read(l);
				return b.Merge(w, l.Found, b.All(), null);
			}
			foreach ((AutoWhere where, string name) in new[] { (AutoWhere.Printing, "Test Port"), (AutoWhere.SignIn, "Test"), (AutoWhere.SignIn, "Test once") })
			{
				AutoItem i = Now(where).First(x => x.Name == name);
				AutoBook.Answer a = b.Set(i, false);
				AutoItem off = Now(where).First(x => x.Name == name);
				bool changed = !RegBranch.Same(before, RegKeys.Branch(top, new List<string>(), out _));
				AutoBook.Answer c = b.Set(off, true);
				RegBranch after = RegKeys.Branch(top, new List<string>(), out _)!;
				if (a.Wrong != null || off.On || !changed || c.Wrong != null || c.Conflict != null || !RegBranch.Same(before, after) && !RegBranch.Same(before, Without(after)))
				{
					said.Add(name + ": " + a + " " + c + " off " + !off.On + " changed " + changed);
				}
			}
			t.Check("in the real registry, below a key of its own: off and back, the same to the letter", said.Count == 0, string.Join(" | ", said));
			t.Check("the real one below no key changes nothing in a test", new AutoReal().Apply(RegStep.Value(run, "x", RegVal.Of("x", "x"))) == RegKeys.Denied);
		}
		finally
		{
			int e = RegKeys.Exists(top) ? RegKeys.Delete(top) : 0;
			t.Check("the key of the test is gone", e == 0 && !RegKeys.Exists(top), RegKeys.Why(e));
		}
	}

	// (the list of switches was not there before: Windows makes it empty at the first use, and so do we)
	private static RegBranch Without(RegBranch b)
	{
		RegBranch c = new RegBranch(b.Name) { Guard = b.Guard };
		c.Values.AddRange(b.Values);
		c.Subs.AddRange(b.Subs.Select(Without).Where(s => s.Name != "Explorer" && (s.Name != "StartupApproved" || s.Subs.Count > 0)));
		return c;
	}

	// ---- the window

	private static (ActivityWindow W, AutoPage P) Open(AppsDiagnostics.Test t, IAutoHost? host, IAutoDisk? disk, double width = 1040.0, double height = 700.0, bool wait = true)
	{
		(AutoPage.QaHost, AutoPage.QaDisk) = (host, disk);
		ActivityWindow.QaForget();
		ActivityWindow w = new ActivityWindow(_sharp ? "Users" : AutoPage.Title);
		t.Show(w, width, height);
		if (_sharp)
		{
			w.Palette.HighContrast = true;
			typeof(HubPalette).GetMethod("FillHighContrast", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(w.Palette, null);
			w.Open(AutoPage.Title);
		}
		AutoPage p = w.QaPage<AutoPage>(AutoPage.Title);
		if (wait)
		{
			t.Until(() => p.QaRead && !p.QaChecking, 20000);
			t.Rest(120);
		}
		return (w, p);
	}

	private static void Window(AppsDiagnostics.Test t)
	{
		Pc pc = new Pc { Slow = 12 };
		Memory disk = new Memory();
		(ActivityWindow w, AutoPage p) = Open(t, pc, disk, wait: false);
		AutoList l = p.QaList;
		bool early = t.Until(() => p.QaItem("Contoso Chat") != null, 1000) && p.QaChecking;
		// While the rest comes in, the row under the mouse and the chosen one stay where they are.
		string key = p.QaItem("Contoso Chat")!.Key;
		l.Select(key, true);
		t.Until(() => p.QaRead, 4000);
		double at = l.QaPlace(key), most = 0.0;
		long end = Environment.TickCount64 + 5000;
		while (p.QaChecking && Environment.TickCount64 < end)
		{
			t.Rest(10);
			most = Math.Max(most, Math.Abs(l.QaPlace(key) - at));
		}
		t.Check("the quick places are there first, and the rest moves nothing", early && most < 0.5 && !p.QaChecking, $"first {p.QaFirst} ms, the quick ones {p.QaQuick} ms, all {p.QaAll} ms, looked at {p.QaSigned} ms, moved {most:0.0} px");
		string[] shown = l.QaRows.Where(r => r.Item != null).Select(r => r.Item!.Name).ToArray();
		t.Check("what belongs to Windows is hidden by its signature", !shown.Contains("SecurityHealth") && !shown.Contains("PasswordProvider") && shown.Contains("Teams") && shown.Contains("Northwind Filter") && shown.Contains("Load"), string.Join(", ", shown));
		t.Check("the places say what is hidden", p.QaNote(AutoWhere.Known) == "Only what belongs to Windows" && w.QaFoot.Contains("hidden"), p.QaNote(AutoWhere.Known) + " | " + w.QaFoot);
		string unsigned = p.QaOnly("Unsigned", true), missing = p.QaOnly("Missing", true);
		t.Check("only what is not signed", unsigned.Contains("Northwind Licence") && !unsigned.Contains("Contoso Chat") && unsigned.Contains("helper", StringComparison.OrdinalIgnoreCase), unsigned);
		t.Check("only what is missing", missing.Contains("Old Player") && !missing.Contains("Contoso Chat"), missing);
		p.QaOnly("Missing", false);
		p.QaOnly("hide", false);
		t.Check("with Windows' own", l.QaRows.Any(r => r.Item?.Name == "SecurityHealth"));
		t.Check("the ways of Windows to sign in are locked now", p.QaItem("PasswordProvider", AutoWhere.Logon)!.Locked != null);
		p.QaOnly("hide", true);
		w.Search("northwind");
		t.Rest(30);
		t.Check("the search looks at makers and files", l.QaRows.Where(r => r.Item != null).All(r => (r.Item!.Name + r.Item.File + r.Item.Command + r.Item.Place).Contains("northwind", StringComparison.OrdinalIgnoreCase)) && l.QaRows.Count(r => r.Item != null) > 6, l.QaRows.Count(r => r.Item != null).ToString());
		w.Search("no such thing");
		t.Rest(30);
		t.Check("nothing found is said", l.QaRows.Count == 0);
		w.Search("");

		// A switch: it moves at once, and the row stays although a filter would take it away.
		void Turn(string name, bool on, AutoWhere where)
		{
			p.QaTurn(p.QaItem(name, where)!, on);
			t.Until(() => !p.QaBusy && p.QaItem(name, where)?.On == on, 3000);
			t.Rest(60);
		}
		Turn("Contoso Chat", false, AutoWhere.SignIn);
		t.Check("switched off", p.QaItem("Contoso Chat", AutoWhere.SignIn) is { On: false, Mine: true } && disk.Files.Count == 1 && w.QaFoot.Contains("does not start by itself any more"), w.QaFoot);
		l.Select(p.QaItem("Contoso Chat", AutoWhere.SignIn)!.Key, true);
		p.QaDetails(true);
		t.Rest(80);
		t.Check("the details say it", p.QaPane.QaText.Contains("switched off here on") && p.QaPane.QaText.Contains("1.8 s"), p.QaPane.QaText.Replace("\n", " / "));
		p.QaPane.QaSum();
		t.Check("the check sum when it is asked for", t.Until(() => p.QaPane.QaText.Contains("9f86d081"), 2000));
		double y = l.QaPlace(p.QaItem("Contoso Chat", AutoWhere.SignIn)!.Key);
		string on = p.QaItem("Contoso Chat", AutoWhere.SignIn)!.Key;
		t.Check("the whole height of a row takes the mouse, and its switch is its left end", l.QaUnder(20.0, y + 1.0) == (on, true) && l.QaUnder(20.0, y + 43.0) == (on, true) && l.QaUnder(120.0, y + 20.0) == (on, false) && l.QaUnder(20.0, 10.0) == (".SignIn", false), l.QaUnder(20.0, y + 1.0) + " " + l.QaUnder(120.0, y + 20.0) + " " + l.QaUnder(20.0, 10.0));
		p.QaPutBack(p.QaItem("Contoso Chat", AutoWhere.SignIn)!);
		t.Until(() => !p.QaBusy && p.QaItem("Contoso Chat", AutoWhere.SignIn) is { On: true, Mine: false }, 3000);
		t.Check("and put back", disk.Files.Count == 0 && p.QaItem("Contoso Chat", AutoWhere.SignIn) is { On: true, Mine: false });
		p.QaTurn(p.QaItem("Remote Procedure Call (RPC)", AutoWhere.Services)!, false);
		t.Check("a locked one says why and does nothing", w.QaFoot.Contains("does not start without it") && pc.Was.Count == 0, w.QaFoot);
		p.QaTurn(p.QaItem("Northwind Filter", AutoWhere.Drivers)!, false);
		bool asked = w.QaAsked.Contains("may stop working");
		w.QaAnswer("Cancel");
		t.Rest(40);
		bool kept = pc.Was.Count == 0;
		p.QaTurn(p.QaItem("Northwind Filter", AutoWhere.Drivers)!, false);
		w.QaAnswer("Switch off");
		t.Until(() => p.QaItem("Northwind Filter", AutoWhere.Drivers) is { On: false, Mine: true }, 3000);
		t.Check("a driver asks first", asked && kept && pc.Own.First(s => s.Name == "nwfilter").Start == "Off", w.QaFoot);
		p.QaPutBack(p.QaItem("Northwind Filter", AutoWhere.Drivers)!);
		t.Until(() => p.QaItem("Northwind Filter", AutoWhere.Drivers) is { On: true, Mine: false }, 3000);
		t.Check("and is as it was", pc.Own.First(s => s.Name == "nwfilter").Start == "Automatic" && pc.Was.Count == 0);
		// two changes at once: the reading after the first ends after the one that came with the second
		string monitors = AutoLook.Control + @"\Print\Monitors";
		string port = pc.State();
		p.QaTurn(p.QaItem("Northwind Port", AutoWhere.Printing)!, false);
		pc.Nap = (monitors, 500);
		w.QaAnswer("Switch off");
		t.Until(() => !p.QaBusy, 3000);
		p.QaTurn(p.QaItem("Northwind Port", AutoWhere.Printing)!, true);
		t.Until(() => !p.QaBusy, 3000);
		t.Rest(900);
		t.Check("off and on again faster than the list is read", pc.Nap.Key == null && p.QaItem("Northwind Port", AutoWhere.Printing) is { On: true, Mine: false } && disk.Files.Count == 0 && pc.State() == port, p.QaItem("Northwind Port", AutoWhere.Printing) is AutoItem np ? np.On + " " + np.Mine + " " + w.QaFoot : "it is not there");

		// deleted while the switch is still at work
		pc.Drag = 250;
		p.QaTurn(p.QaItem("Northwind Port", AutoWhere.Printing)!, false);
		w.QaAnswer("Switch off");
		bool amid = p.QaBusy && p.QaItem("Northwind Port", AutoWhere.Printing) is { On: false, Mine: false };
		p.QaErase(p.QaItem("Northwind Port", AutoWhere.Printing)!);
		bool warned = amid && t.Until(() => w.QaAsked.Contains("cannot be undone"), 15000);
		pc.Drag = 0;
		w.QaAnswer("Delete");
		t.Until(() => p.QaItem("Northwind Port", AutoWhere.Printing) == null, 3000);
		t.Rest(150);   // (and no older reading brings it back)
		t.Check("deleted for good only after a question", warned && p.QaItem("Northwind Port", AutoWhere.Printing) == null && disk.Files.Count == 0, $"asked first: {warned}; then {(p.QaItem("Northwind Port", AutoWhere.Printing) is AutoItem left ? $"there, on {left.On}, mine {left.Mine}, can go {left.Erasable}" : "gone")}; copies {string.Join(", ", disk.Files.Keys)}; \"{w.QaFoot}\" \"{w.QaAsked}\"");

		p.QaRemember();
		t.Until(() => disk.Files.ContainsKey("saved.txt") && p.QaRead && !p.QaChecking, 8000);
		pc.Put(Pc.U + AutoLook.Cv + @"\Run", "Newcomer", @"C:\Program Files\Contoso\chat.exe");
		p.Fresh();
		t.Until(() => p.QaItem("Newcomer") is { News: true } && !p.QaChecking, 8000);
		string news = p.QaOnly("News", true);
		t.Check("new since the saved state", news == "Newcomer" && !w.QaFoot.Contains("cannot be compared"), news + " | " + w.QaFoot);
		disk.Files["saved.txt"] = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(disk.Files["saved.txt"]).Replace("\nadmin\t1", ""));
		p.Fresh();
		t.Until(() => w.QaFoot.Contains("cannot be compared") && !p.QaChecking, 8000);
		t.Check("with a state of an older version it says what is not compared", w.QaFoot.Contains("Tasks and WMI cannot be compared with that state") && p.QaItem("Newcomer") is { News: true }, w.QaFoot);
		p.QaOnly("News", false);

		// The keys.
		l.QaKey(Key.Home);
		bool head = l.Now is { Item: null };
		int open = l.QaRows.Count;
		l.QaKey(Key.Left);
		bool shut = l.QaRows.Count < open && l.Now!.Shut;
		l.QaKey(Key.Right);
		l.QaKey(Key.Down);
		bool item = l.Selected != null && l.QaRows.Count == open;
		l.QaKey(Key.End);
		t.Rest(40);
		string last = l.Now!.Key;
		l.QaKey(Key.Left);
		t.Check("the keys walk, open and close", head && shut && item && last == l.QaRows[^1].Key, $"{head} {shut} {item}");
		t.Rest(900);

		// Nobody touches it: nothing is drawn, nothing moves, nothing is read.
		int drawn = l.QaDrawn, verified = pc.Verified;
		TimeSpan cpu = Process.GetCurrentProcess().TotalProcessorTime;
		t.Rest(1500);
		double used = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds;
		t.Check("at rest it does nothing", l.QaDrawn == drawn && pc.Verified == verified && Frames.QaMoving == 0 && used < 60.0, $"{l.QaDrawn - drawn} drawn, {used:0} ms of the processor in 1.5 s");
		t.Check("only what is on the screen is drawn", l.QaVisuals < 20, l.QaVisuals + " of " + l.QaRows.Count);
		w.Close();

		// One place that breaks says so, and the others are there.
		pc.Breaks = "tasks";
		(w, p) = Open(t, pc, disk);
		t.Check("a place that breaks says so, the others are there", p.QaNote(AutoWhere.Tasks).Contains("does not answer") && p.QaItem("Contoso Chat") != null && p.QaItem("Northwind watcher") != null, p.QaNote(AutoWhere.Tasks));
		w.Close();
		pc.Breaks = null;

		// Closed in the middle of reading.
		(w, p) = Open(t, pc, disk, wait: false);
		w.Close();
		t.Rest(400);
		WeakReference gone = Held(t, pc, disk);
		for (int i = 0; i < 8 && gone.IsAlive; i++)
		{
			t.Rest(80);
			GC.Collect();
			GC.WaitForPendingFinalizers();
		}
		t.Check("a closed window leaves nothing behind", !gone.IsAlive);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference Held(AppsDiagnostics.Test t, Pc pc, Memory disk)
	{
		(ActivityWindow w, AutoPage p) = Open(t, pc, disk);
		p.QaList.Select(p.QaItem("Teams")!.Key, true);
		t.Rest(100);
		w.Close();
		(AutoPage.QaHost, AutoPage.QaDisk) = (null, null);
		return new WeakReference(p);
	}

	// ---- this PC, only read

	private static void Real(AppsDiagnostics.Test t)
	{
		AutoReal h = new AutoReal();
		long clean = Kept();
		First(t, h);
		t.Rest(200);
		long before = Kept();
		Second(t, h);
		t.Rest(300);
		t.Note($"memory: {clean / 1024} KB before the first opening, {before / 1024} KB after it (what stays is who signed which file), {Kept() / 1024} KB after the second");
		// Again and again: nothing of it may add up.
		List<int> handles = new List<int>();
		for (int n = 0; n < 8; n++)
		{
			Second(t, h, quiet: true);
			t.Rest(250);
			Kept();
			using Process own = Process.GetCurrentProcess();
			handles.Add(own.HandleCount);
		}
		t.Check("opened again and again it keeps nothing", handles.Skip(5).Average() - handles.Skip(2).Take(3).Average() < 15.0, "handles " + string.Join(", ", handles) + "; " + Kept() / 1024 + " KB");
	}

	private static long Kept()
	{
		GC.Collect();
		GC.WaitForPendingFinalizers();
		return GC.GetTotalMemory(true);
	}

	// (on their own, so that nothing of the test holds the page when the memory is measured)
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	private static void First(AppsDiagnostics.Test t, AutoReal h)
	{
		(ActivityWindow w, AutoPage p) = Open(t, h, new Memory(), wait: false);
		Stopwatch since = Stopwatch.StartNew();
		TimeSpan cpu = Process.GetCurrentProcess().TotalProcessorTime;
		t.Until(() => p.QaRead, 30000);
		t.Until(() => p.QaItems.All(i => i.File.Length == 0 || AutoFiles.InWindows(i.File) || p.QaSign(i) != AutoSign.Later), 45000);
		long others = since.ElapsedMilliseconds;
		t.Until(() => !p.QaChecking, 45000);
		t.Note($"the processor for all of it: {(Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds:0.0} s");
		t.Rest(300);
		t.Note($"this PC: the first after {p.QaFirst} ms, the quick ones after {p.QaQuick} ms, those of others known after {others} ms, all after {p.QaAll} ms, every file looked at after {p.QaSigned} ms; {p.QaItems.Count()} entries; {p.QaTimes}");
		foreach (AutoPlace place in AutoPlace.All)
		{
			AutoItem[] of = p.QaItems.Where(i => i.Where == place.Where).ToArray();
			t.Note($"     {place.Where}: {of.Length}, not Windows' {of.Count(i => !p.QaOfWindows(i))}, locked {of.Count(i => i.Locked != null)}, missing {of.Count(i => p.QaSign(i).State == AutoState.Gone)}, not signed {of.Count(i => p.QaSign(i).State is AutoState.Not or AutoState.Wrong)}; {p.QaNote(place.Where)}");
		}
		t.Note("       in the folder of Windows and not signed: " + string.Join(", ", p.QaItems.Where(i => AutoFiles.InWindows(i.File) && p.QaSign(i).State == AutoState.Not).Select(i => i.Where + " " + i.Name + " " + Path.GetFileName(i.File)).Distinct().Take(40)));
		foreach (AutoItem i in p.QaItems.Where(i => p.QaSign(i).State is AutoState.Gone or AutoState.Unknown or AutoState.Wrong).Take(60))
		{
			t.Note("       " + p.QaSign(i).State + ": " + i.Where + " " + i.Name + " | " + i.Command + " | " + i.File);
		}
		_first = p.QaFirst;
		w.Close();
	}

	// The second opening, as it is from then on.
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	private static void Second(AppsDiagnostics.Test t, AutoReal h, bool quiet = false)
	{
		Stopwatch sw = Stopwatch.StartNew();
		(ActivityWindow w, AutoPage p) = Open(t, h, new Memory(), wait: false);
		t.Until(() => p.QaRead && !p.QaChecking, 45000);
		if (quiet)
		{
			w.Close();
			return;
		}
		t.Note($"again: window and page {sw.ElapsedMilliseconds} ms in all, the first after {p.QaFirst} ms, the quick ones {p.QaQuick} ms, all {p.QaAll} ms, looked at {p.QaSigned} ms; {p.QaTimes}");
		// (the better of the two: what the PC does beside it is not what is measured here)
		t.Check("the first places of this PC are there in time", Math.Min(_first, p.QaFirst) < 150, _first + " ms and " + p.QaFirst + " ms");
		t.Rest(200);
		_real = t.Shot(w);
		w.Close();
	}

	private static bool _sharp;   // the page in the colours of high contrast

	private static BitmapSource? _real;

	private static int _first;

	// ---- pictures: two sheets and no more

	private static void Looks(AppsDiagnostics.Test t)
	{
		List<BitmapSource> one = new List<BitmapSource>(), two = new List<BitmapSource>();
		void Take(List<BitmapSource> into, StyleKind kind, bool dark, double width, double height, double scale, Action<ActivityWindow, AutoPage> then, bool sharp = false)
		{
			_sharp = sharp;
			ShellTheme.ForceForTest(dark);
			(WindowGlass.Qa, ShellStyle.ForTest, FilesLook.ForTest) = (kind == StyleKind.Mac, kind, kind);
			try
			{
				Pc pc = new Pc();
				Memory disk = new Memory();
				AutoBook b = new AutoBook(pc, disk);
				b.Set(Read(pc, b).First(i => i.Name == "taskmgr.exe"), false);
				(ActivityWindow w, AutoPage p) = Open(t, pc, disk, width, height);
				then(w, p);
				t.Rest(450);
				into.Add(t.Shot(w, scale));
				w.Close();
				t.Rest(30);
			}
			finally
			{
				(WindowGlass.Qa, ShellStyle.ForTest, FilesLook.ForTest) = (false, null, null);
				ShellTheme.ForceForTest(true);
				_sharp = false;
			}
		}
		foreach (bool dark in new[] { true, false })
		{
			foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
			{
				Take(one, kind, dark, 1040.0, 700.0, 1.0, (_, p) =>
				{
					p.QaList.Select(p.QaItem(kind is StyleKind.Mac or StyleKind.Windows81 ? "Contoso Chat" : "Old Player", AutoWhere.SignIn)!.Key, true);
					p.QaList.QaPoint(p.QaItem("Teams")!.Key);
				});
			}
		}
		Take(two, StyleKind.Mac, true, 1040.0, 700.0, 1.0, (_, p) => { p.QaDetails(false); p.QaOnly("hide", false); p.QaList.QaScroll(p.QaList.QaTop + p.QaList.QaPlace(".Services") - 60.0); });
		Take(two, StyleKind.Mac, true, 640.0, 420.0, 1.5, (_, p) => p.QaList.Select(p.QaItem("Northwind Licence", AutoWhere.SignIn)!.Key, true));
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows7 })
		{
			Take(two, kind, false, 1040.0, 480.0, 1.0, (_, p) => { p.QaList.Select(p.QaItem("Contoso Chat", AutoWhere.SignIn)!.Key, true); p.QaList.QaPoint(p.QaItem("Music")!.Key); }, sharp: true);
		}
		Take(two, StyleKind.Windows11, false, 760.0, 560.0, 1.5, (_, p) => { p.QaOnly("hide", false); p.QaList.QaScroll(p.QaList.QaTop + p.QaList.QaPlace(".Logon") - 40.0); });
		Take(two, StyleKind.Mac, true, 640.0, 420.0, 1.5, (_, p) => { p.QaList.Select(p.QaItem("Northwind Licence", AutoWhere.SignIn)!.Key, true); p.QaDetails(true); });
		Take(two, StyleKind.Mac, false, 700.0, 620.0, 1.5, (_, p) => { p.QaRemember(); t.Rest(700); p.QaList.Select(p.QaItem("Northwind Licence", AutoWhere.SignIn)!.Key, true); });
		Take(two, StyleKind.Mac, true, 1040.0, 560.0, 1.0, (w, p) => p.QaTurn(p.QaItem("Northwind Filter", AutoWhere.Drivers)!, false));
		Take(two, StyleKind.Mac, true, 1400.0, 820.0, 1.0, (_, p) => { p.QaDetails(false); p.QaOnly("Mine", true); });
		if (_real != null)
		{
			two.Insert(1, _real);
		}
		if (_asked != null)
		{
			two.Add(_asked);
		}
		t.Save(Sheet(one, 2), "styles");
		t.Save(Sheet(two, 2), "more");
	}

	private static BitmapSource Sheet(List<BitmapSource> all, int across)
	{
		double width = all.Max(b => b.PixelWidth) * across, height = 0.0;
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			for (int i = 0; i < all.Count; i += across)
			{
				double x = 0.0, high = 0.0;
				foreach (BitmapSource b in all.Skip(i).Take(across))
				{
					dc.DrawImage(b, new Rect(x, height, b.PixelWidth, b.PixelHeight));
					(x, high) = (x + width / across, Math.Max(high, b.PixelHeight));
				}
				height += high;
			}
		}
		RenderTargetBitmap r = new RenderTargetBitmap((int)width, (int)height, 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(v);
		r.Freeze();
		return r;
	}
}
