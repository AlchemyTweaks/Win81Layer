#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Win81Layer;

// The program a click is handed to, as Windows itself would do it. Electron: it finds its own notification again by the tag.
internal sealed record NoticeReceiver(Guid Class, string Server, bool Electron);

// The icon that has sent a message, as it is now.
internal readonly record struct TrayBalloon(nint Owner, uint Id, uint Callback, uint Version)
{
	internal bool Click()
	{
		System.Drawing.Point at = System.Windows.Forms.Cursor.Position;
		return Callback != 0u && TrayReader.Deliver(Owner, Callback, Id, Version, TrayEvent.BalloonClick, at.X, at.Y) == TrayReader.Delivery.Sent;
	}
}

// The six ways of a click, the first that fits. Tray: the message of a tray icon; its program is told as Windows tells it.
internal enum NoticeRoute { None, Link, Receiver, Known, Packaged, Tray, Window }

internal readonly record struct NoticeStep(NoticeRoute By, string Arguments = "")
{
	public override string ToString() => By.ToString();
}

// A click, a button or an answer handed to the program it came from; taking a notification out of Windows; and putting one off.
internal static class NoticesClick
{
	// --- which way: decided from what is known, nothing is opened ---

	internal static NoticeStep Route(Notice n, NoticeSource s, NoticeReceiver? receiver, bool runs, int button, bool answered, Func<string, bool> registered)
	{
		if (button >= 0)
		{
			NoticeStep none = new NoticeStep(NoticeRoute.None);
			if (button >= n.Buttons.Count)
			{
				return none;
			}
			NoticeButton b = n.Buttons[button];
			if (b.Act == NoticeAct.Link)
			{
				return NoticesKnown.MayOpen(b.Arguments, registered) ? new NoticeStep(NoticeRoute.Link, b.Arguments) : none;
			}
			if (b.Act is not (NoticeAct.Program or NoticeAct.Background) || receiver == null || (receiver.Electron && !runs))
			{
				return none;
			}
			string tag = "&tag=" + n.Tag;
			return new NoticeStep(NoticeRoute.Receiver, b.Arguments.Length > 0 || !receiver.Electron ? b.Arguments : answered ? "type=reply" + tag : "type=action&action=" + button + tag);
		}
		if (n.Kind == NoticeKind.Balloon)
		{
			return new NoticeStep(NoticeRoute.Tray);
		}
		if (s.Activation == "protocol" && NoticesKnown.MayOpen(s.Launch, registered))
		{
			return new NoticeStep(NoticeRoute.Link, s.Launch);
		}
		if (receiver != null && s.Activation != "protocol")
		{
			if (s.HasLaunch || !receiver.Electron)
			{
				return new NoticeStep(NoticeRoute.Receiver, s.Launch);
			}
			if (runs && n.Tag.Length > 0)
			{
				return new NoticeStep(NoticeRoute.Receiver, "type=click&tag=" + n.Tag);
			}
		}
		if (NoticesKnown.Link(n.Program, n.Group) is string link && registered(link[..link.IndexOf(':')]))
		{
			return new NoticeStep(NoticeRoute.Known, link);
		}
		return receiver == null && NoticesKnown.IsPackaged(n.Program) && s.Activation != "protocol" ? new NoticeStep(NoticeRoute.Packaged, s.Launch) : new NoticeStep(NoticeRoute.Window);
	}

	// What the card can promise.
	internal static Notice Ways(Notice n, NoticeSource s, NoticeReceiver? receiver, bool runs, bool canPlan, Func<string, bool> registered)
	{
		bool reaches = receiver != null && (!receiver.Electron || runs);
		bool needs = n.Buttons.Any(static b => b.Act is NoticeAct.Program or NoticeAct.Background) || n.Inputs.Any(i => !n.Buttons.Any(b => b.Act == NoticeAct.Snooze && b.Beside == i.Id));
		bool links = n.Buttons.All(b => b.Act != NoticeAct.Link || NoticesKnown.MayOpen(b.Arguments, registered));
		return n with
		{
			Way = Route(n, s, receiver, runs, -1, false, registered).By == NoticeRoute.Window ? NoticeWay.Program : NoticeWay.Place,
			Answers = (n.Buttons.Count > 0 || n.Inputs.Count > 0) && links && (reaches || !needs),
			CanRemind = canPlan && n.Kind == NoticeKind.Program && s.Xml.Length > 0
		};
	}

	// --- who receives ---

	// Its receiver, when the file that is started for it is really there.
	internal static NoticeReceiver? ReceiverOf(string program)
	{
		try
		{
			if (NoticesKnown.TrayNumber(program) != null || (OwnWord(program) ?? FromShortcut(program)) is not Guid id || id == Guid.Empty)
			{
				return null;
			}
			string key = @"CLSID\" + id.ToString("B");
			using RegistryKey? server = Registry.ClassesRoot.OpenSubKey(key + @"\LocalServer32");
			string? line = server?.GetValue(null) as string;
			if (string.IsNullOrWhiteSpace(line))
			{
				// (a program from the Store keeps its receiver in its package, where only Windows finds it)
				using RegistryKey? packed = NoticesKnown.IsPackaged(program) ? Registry.ClassesRoot.OpenSubKey(@"PackagedCom\ClassIndex\" + id.ToString("B")) : null;
				return packed is { SubKeyCount: > 0 } ? new NoticeReceiver(id, "", false) : null;
			}
			string file = ProgramOf(line);
			return File.Exists(file) ? new NoticeReceiver(id, file, IsElectron(file)) : null;
		}
		catch (Exception)
		{
			return null;
		}
	}

	private static Guid? OwnWord(string program)
	{
		using RegistryKey? k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\AppUserModelId\" + program) ?? Registry.LocalMachine.OpenSubKey(@"Software\Classes\AppUserModelId\" + program);
		return Guid.TryParse(k?.GetValue("CustomActivator") as string, out Guid id) ? id : null;
	}

	// The program in a line like "C:\a b\c.exe" -Embedding, with or without the quotes.
	internal static string ProgramOf(string line)
	{
		line = Environment.ExpandEnvironmentVariables(line.Trim());
		if (line.StartsWith('"'))
		{
			int end = line.IndexOf('"', 1);
			return end > 0 ? line[1..end] : line.Trim('"');
		}
		int exe = line.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
		return exe > 0 ? line[..(exe + 4)] : line;
	}

	private static bool IsElectron(string file) => Path.GetDirectoryName(file) is string dir && (File.Exists(Path.Combine(dir, "resources", "app.asar")) || Directory.Exists(Path.Combine(dir, "resources", "app")) && File.Exists(Path.Combine(dir, "chrome_100_percent.pak")));

	private static readonly PROPERTYKEY Activator_ = new PROPERTYKEY { Set = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Number = 26 };

	private static readonly PROPERTYKEY Target_ = new PROPERTYKEY { Set = new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), Number = 2 };

	private static Guid? FromShortcut(string program)
	{
		using Item item = Item.Of(program);
		PROPERTYKEY key = Activator_;
		return item.It != null && item.It.GetCLSID(ref key, out Guid id) == 0 ? id : null;
	}

	private static readonly PROPERTYKEY Id_ = new PROPERTYKEY { Set = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Number = 5 };

	// The name for notifications that an entry of the Start menu carries; null: none, or it cannot be read.
	internal static string? IdOf(string link)
	{
		try
		{
			Guid iid = typeof(IShellItem2).GUID;
			if (SHCreateItemFromParsingName(link, 0, ref iid, out object? made) != 0 || made is not IShellItem2 item)
			{
				return null;
			}
			PROPERTYKEY key = Id_;
			string? id = null;
			if (item.GetString(ref key, out nint text) == 0)
			{
				id = Marshal.PtrToStringUni(text);
				Marshal.FreeCoTaskMem(text);
			}
			Marshal.ReleaseComObject(item);
			return string.IsNullOrWhiteSpace(id) ? null : id;
		}
		catch (Exception)
		{
			return null;
		}
	}

	// The names of all entries of the Start menu.
	internal static List<string> InStartMenu()
	{
		List<string> all = new List<string>();
		object? items = null, folder = null;
		try
		{
			Guid apps = new Guid("1E87508D-89C2-42F0-8A7E-645A0F50CA58"), iid = typeof(IShellItem).GUID, enums = new Guid("94F60519-2850-4924-AA5A-D15E84868039"), of = typeof(IEnumShellItems).GUID;
			if (SHGetKnownFolderItem(ref apps, 0, 0, ref iid, out folder) != 0 || folder is not IShellItem f || f.BindToHandler(0, ref enums, ref of, out items) != 0 || items is not IEnumShellItems each)
			{
				return all;
			}
			while (each.Next(1u, out IShellItem? one, out uint got) == 0 && got == 1u && one != null)
			{
				if (one.GetDisplayName(0x80018001u, out nint text) == 0)   // (its name below the folder: that is the one for notifications)
				{
					if (Marshal.PtrToStringUni(text) is { Length: > 0 } name)
					{
						all.Add(name);
					}
					Marshal.FreeCoTaskMem(text);
				}
				Marshal.ReleaseComObject(one);
			}
		}
		catch (Exception)
		{
		}
		finally
		{
			if (items != null)
			{
				Marshal.ReleaseComObject(items);
			}
			if (folder != null)
			{
				Marshal.ReleaseComObject(folder);
			}
		}
		return all;
	}

	// The program file the Start menu starts for this name.
	internal static string? FileOf(string program)
	{
		if (NoticesKnown.TrayNumber(program) is string number)
		{
			return NoticesStore.TrayProgram(number);
		}
		if (program.Length > 3 && program[1] == ':' && program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			return program.Replace('/', '\\');
		}
		try
		{
			using Item item = Item.Of(program);
			PROPERTYKEY key = Target_;
			if (item.It == null || item.It.GetString(ref key, out nint text) != 0)
			{
				return null;
			}
			string? path = Marshal.PtrToStringUni(text);
			Marshal.FreeCoTaskMem(text);
			return path is { Length: > 3 } && path[1] == ':' ? path : null;
		}
		catch (Exception)
		{
			return null;
		}
	}

	// One of its processes lives. By the names of Windows' own list: no process is opened.
	internal static bool Runs(string program, NoticeReceiver? receiver)
	{
		string? file = receiver is { Server.Length: > 0 } ? receiver.Server : FileOf(program);
		return file != null && Ids(Path.GetFileNameWithoutExtension(file)).Count > 0;
	}

	internal static HashSet<uint> Ids(string name)
	{
		HashSet<uint> ids = new HashSet<uint>();
		foreach (Process p in Process.GetProcessesByName(name))
		{
			ids.Add((uint)p.Id);
			p.Dispose();
		}
		return ids;
	}

	internal static bool Registered(string scheme)
	{
		try
		{
			using RegistryKey? k = Registry.ClassesRoot.OpenSubKey(scheme);
			return k?.GetValue("URL Protocol") != null;
		}
		catch (Exception)
		{
			return false;
		}
	}

	// --- doing it ---

	internal const int LimitMs = 5000;

	// On a thread of its own, which is left alone when it has not come back in time: the other program may be standing still.
	internal static Task<NoticeDone> Go(Notice n, NoticeSource s, int button, IReadOnlyDictionary<string, string> answers)
	{
		TaskCompletionSource<NoticeDone> done = new TaskCompletionSource<NoticeDone>(TaskCreationOptions.RunContinuationsAsynchronously);
		Thread t = new Thread(delegate()
		{
			NoticeDone how = NoticeDone.Failed;
			NoticeStep step = default;
			try
			{
				NoticeReceiver? receiver = ReceiverOf(n.Program);
				step = Route(n, s, receiver, receiver is { Electron: true } && Runs(n.Program, receiver), button, answers.Count > 0, Registered);
				how = Do(n, step, receiver, answers, button >= 0);
				Logger.Log($"Notices: click for {n.Program} by {step.By}: {how}");
			}
			catch (Exception ex)
			{
				Logger.Log($"Notices: click for {n.Program} by {step.By}: {ex.GetType().Name} 0x{ex.HResult:X8}");
			}
			done.TrySetResult(how);
		}) { IsBackground = true, Name = "NoticeClick" };
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
		Timer? limit = null;
		limit = new Timer(delegate { done.TrySetResult(NoticeDone.Failed); limit?.Dispose(); }, null, LimitMs, Timeout.Infinite);
		_ = done.Task.ContinueWith(delegate { limit.Dispose(); }, TaskScheduler.Default);
		return done.Task;
	}

	private static NoticeDone Do(Notice n, NoticeStep step, NoticeReceiver? receiver, IReadOnlyDictionary<string, string> answers, bool button)
	{
		NoticeDone good = button ? NoticeDone.Sent : NoticeDone.Place;
		switch (step.By)
		{
		case NoticeRoute.Link or NoticeRoute.Known:
			return Open(step.Arguments) ? NoticeDone.Place : NoticeDone.Failed;
		case NoticeRoute.Receiver when receiver != null:
			if (Hand(n.Program, receiver.Class, step.Arguments, answers))
			{
				return good;
			}
			return button ? NoticeDone.Failed : Forward(n.Program);   // (refused, for instance because it runs with fewer rights: then at least the program)
		case NoticeRoute.Packaged:
			return Start(n.Program, step.Arguments) ? NoticeDone.Place : NoticeDone.Failed;
		case NoticeRoute.Tray:
			return FileOf(n.Program) is string exe && TrayHostService.BalloonOf(Path.GetFileNameWithoutExtension(exe)) is TrayBalloon b && b.Click() ? NoticeDone.Place : Forward(n.Program);
		case NoticeRoute.Window:
			return Forward(n.Program);
		default:
			return NoticeDone.Failed;
		}
	}

	private static bool Open(string address)
	{
		if (WebOpen.IsWeb(address))
		{
			WebOpen.Url(address);
			return true;
		}
		using Process? _ = Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
		return true;
	}

	private static bool Hand(string program, Guid cls, string arguments, IReadOnlyDictionary<string, string> answers)
	{
		Guid iid = typeof(INotificationActivationCallback).GUID;
		if (CoCreateInstance(ref cls, 0, 4u, ref iid, out object? made) != 0 || made is not INotificationActivationCallback to)   // CLSCTX_LOCAL_SERVER: never its code in our process
		{
			return false;
		}
		try
		{
			CoAllowSetForegroundWindow(made, 0);
			NOTIFICATION_USER_INPUT_DATA[] said = answers.Select(static a => new NOTIFICATION_USER_INPUT_DATA { Key = a.Key, Value = a.Value }).ToArray();
			return to.Activate(program, arguments.Length == 0 ? null : arguments, said.Length == 0 ? null : said, (uint)said.Length) >= 0;
		}
		finally
		{
			Marshal.FinalReleaseComObject(made);
		}
	}

	private static bool Start(string program, string arguments)
	{
		Guid cls = new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C"), iid = typeof(IApplicationActivationManager).GUID;
		if (CoCreateInstance(ref cls, 0, 4u, ref iid, out object? made) != 0 || made is not IApplicationActivationManager m)
		{
			return false;
		}
		CoAllowSetForegroundWindow(made, 0);
		return m.ActivateApplication(program, arguments, 0, out _) >= 0;
	}

	// Its window comes to the front; without one it is started. Never the other way round: a second click must not put it away.
	private static NoticeDone Forward(string program)
	{
		nint w = WindowOf(program);
		if (w != 0)
		{
			if (IsIconic(w))
			{
				ShowWindowAsync(w, 9);
			}
			SetForegroundWindow(w);
			nint front = GetForegroundWindow();
			if (front != w)
			{
				ForegroundBroker.Run(GetWindowThreadProcessId(front, out _), front, () => SetForegroundWindow(w), 600, () => IsWindow(w));
			}
			return NoticeDone.Program;
		}
		string? file = NoticesKnown.TrayNumber(program) != null ? FileOf(program) : null;
		if (file == null && NoticesKnown.TrayNumber(program) != null)
		{
			return NoticeDone.Failed;
		}
		return AppLauncher.TryLaunch(file ?? AppLauncher.AppsFolderPrefix + program, null, file == null ? program : null, false, out _) ? NoticeDone.Program : NoticeDone.Failed;
	}

	// (programs of the virus scanner are not opened, not even to ask for their name: it takes that for an attack. Its own notices stay with Windows.)
	private static readonly string[] Guards = { "ccSvcHst", "SavUI", "webextbridge", "Smc", "SmcGui", "SymCorpUI", "sepWscSvc", "sepWscSvc64", "SymantecUI", "NortonUI" };

	// By its name, and by its folder; Windows tells the file of a process without the process being opened. One it does not tell is left out too.
	internal static bool IsGuard(uint pid, HashSet<uint> named, Func<uint, string?> told) => named.Contains(pid) || told(pid) is not string file || file.Contains(@"\Symantec\", StringComparison.OrdinalIgnoreCase);

	private static nint WindowOf(string program)
	{
		HashSet<uint> guards = Guards.SelectMany(Ids).ToHashSet(), mine = FileOf(program) is string file ? Ids(Path.GetFileNameWithoutExtension(file)) : new HashSet<uint>();
		nint byId = 0, byFile = 0;
		EnumWindows(delegate(nint w, nint _)
		{
			if (!IsWindowVisible(w) || GetWindow(w, 4u) != 0 || (GetWindowLongW(w, -20) & 0x80) != 0 || GetWindowTextLengthW(w) == 0)   // owned, a tool window, without a title: no window of a program
			{
				return true;
			}
			GetWindowThreadProcessId(w, out uint pid);
			if (pid == (uint)Environment.ProcessId || IsGuard(pid, guards, ProcessPaths.Told))
			{
				return true;
			}
			if (string.Equals(AppInventory.GetWindowAppId(w) ?? TaskbarWindow.AppIdOfWindow(w), program, StringComparison.OrdinalIgnoreCase))
			{
				byId = w;
				return false;
			}
			byFile = byFile == 0 && mine.Contains(pid) ? w : byFile;
			return true;
		}, 0);
		return byId != 0 ? byId : byFile;
	}

	// --- Windows' own list, and putting one off ---

	internal static bool Remove(long number)
	{
		try
		{
			UserNotificationListener.Current.RemoveNotification((uint)number);
			return true;
		}
		catch (Exception ex)
		{
			Logger.Log("Notices: taking one out of Windows' list: 0x" + ex.HResult.ToString("X8"));
			return false;
		}
	}

	// It comes again as Windows' own plan: also when the launcher is not there, and nothing of it is kept by us.
	internal static bool Later(string program, string xml, string tag, string group, DateTimeOffset at)
	{
		try
		{
			XmlDocument d = new XmlDocument();
			d.LoadXml(xml.TrimEnd('\0').TrimStart('\uFEFF'));
			ScheduledToastNotification t = new ScheduledToastNotification(d, at);
			if (tag.Length > 0)
			{
				t.Tag = tag;
			}
			if (group.Length > 0)
			{
				t.Group = group;
			}
			ToastNotificationManager.CreateToastNotifier(program).AddToSchedule(t);
			return true;
		}
		catch (Exception ex)
		{
			Logger.Log($"Notices: {program} cannot be put off: 0x{ex.HResult:X8}");
			return false;
		}
	}

	// --- the parts of Windows ---

	// The entry of the Start menu with this name.
	private readonly struct Item : IDisposable
	{
		internal readonly IShellItem2? It;

		private Item(IShellItem2? it) => It = it;

		internal static Item Of(string program)
		{
			Guid iid = typeof(IShellItem2).GUID;
			return new Item(SHCreateItemFromParsingName(AppLauncher.AppsFolderPrefix + program, 0, ref iid, out object? made) == 0 ? made as IShellItem2 : null);
		}

		public void Dispose()
		{
			if (It != null)
			{
				Marshal.ReleaseComObject(It);
			}
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct PROPERTYKEY
	{
		public Guid Set;
		public int Number;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct NOTIFICATION_USER_INPUT_DATA
	{
		[MarshalAs(UnmanagedType.LPWStr)] public string Key;
		[MarshalAs(UnmanagedType.LPWStr)] public string Value;
	}

	[ComImport, Guid("53E31837-6600-4A81-9395-75CFFE746F94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface INotificationActivationCallback
	{
		[PreserveSig] int Activate([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] string? arguments, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 3)] NOTIFICATION_USER_INPUT_DATA[]? said, uint count);
	}

	[ComImport, Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IApplicationActivationManager
	{
		[PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] string arguments, int options, out uint process);
	}

	[ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellItem2
	{
		void BindToHandler();
		void GetParent();
		void GetDisplayName();
		void GetAttributes();
		void Compare();
		void GetPropertyStore();
		void GetPropertyStoreWithCreateObject();
		void GetPropertyStoreForKeys();
		void GetPropertyDescriptionList();
		void Update();
		void GetProperty();
		[PreserveSig] int GetCLSID(ref PROPERTYKEY key, out Guid value);
		void GetFileTime();
		void GetInt32();
		[PreserveSig] int GetString(ref PROPERTYKEY key, out nint value);
	}

	[ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellItem
	{
		[PreserveSig] int BindToHandler(nint context, ref Guid to, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? made);
		void GetParent();
		[PreserveSig] int GetDisplayName(uint form, out nint name);
	}

	[ComImport, Guid("70629033-E363-4A28-A567-0DB78006E6D7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IEnumShellItems
	{
		[PreserveSig] int Next(uint count, out IShellItem? item, out uint got);
	}

	private delegate bool EachWindow(nint window, nint context);

	[DllImport("ole32.dll")] private static extern int CoCreateInstance(ref Guid cls, nint outer, uint context, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? made);
	[DllImport("ole32.dll")] private static extern int CoAllowSetForegroundWindow([MarshalAs(UnmanagedType.IUnknown)] object to, nint reserved);
	[DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string name, nint context, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? made);
	[DllImport("shell32.dll")] private static extern int SHGetKnownFolderItem(ref Guid folder, uint flags, nint token, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? made);
	[DllImport("user32.dll")] private static extern bool EnumWindows(EachWindow each, nint context);
	[DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
	[DllImport("user32.dll")] private static extern bool IsWindow(nint window);
	[DllImport("user32.dll")] private static extern bool IsIconic(nint window);
	[DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint which);
	[DllImport("user32.dll")] private static extern int GetWindowLongW(nint window, int index);
	[DllImport("user32.dll")] private static extern int GetWindowTextLengthW(nint window);
	[DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int how);
	[DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();
	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
}
