#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace Win81Layer;

// "Show in folder" of other programs. Windows opens the folder and then looks through its list of folder windows for the one that
// shows it, to choose the file there; it waits up to 20 seconds for that. So a folder that was opened from outside in one of our
// windows stands in that list for a moment, with just enough of a folder window to be told which files are meant.
internal static class FilesShown
{
	internal static int StaysMs = 4000;   // (longer in a test)

	internal static List<string>? Heard;   // tests: what was asked for

	private static readonly Guid Windows = new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39");   // CLSID_ShellWindows

	// Off the UI thread. `list` is Windows' own name of the folder, as it was asked for.
	internal static void Stand(byte[] list, string place, nint window)
	{
		ThreadPool.QueueUserWorkItem(delegate
		{
			IShellWindows? all = null;
			int cookie = 0;
			List<string>? heard = Heard;
			FilesShownWindow one = new FilesShownWindow(list, window);
			try
			{
				all = Activator.CreateInstance(Type.GetTypeFromCLSID(Windows)!) as IShellWindows;
				if (all == null)
				{
					return;
				}
				// Said beforehand, as Windows' own windows do: whoever waits looks at the very moment a window comes into the list,
				// and only then, so its place must be known by that time.
				object at = list, root = null!;
				int thread = GetWindowThreadProcessId(window, out _);
				bool said = all.RegisterPending(thread, ref at, ref root, 1, out _) >= 0;   // SWC_BROWSER
				if (all.Register(one, (int)window, 1, out cookie) < 0)
				{
					return;
				}
				heard?.Add("said beforehand " + said);
				if (!said || heard == null)
				{
					all.OnNavigate(cookie, ref at);
				}
				if (one.Asked.Wait(StaysMs))
				{
					Thread.Sleep(120);   // (several files come one after the other)
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Files, shown for others: " + ex.Message);
			}
			finally
			{
				try
				{
					if (cookie != 0)
					{
						all?.Revoke(cookie);
					}
				}
				catch
				{
				}
				if (all != null)
				{
					Marshal.FinalReleaseComObject(all);
				}
			}
			if (one.Names() is { Count: > 0 } names && heard == null)
			{
				Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate { FilesWindow.Choose(place, names); });
				Logger.Log($"Files: {names.Count} chosen from outside");
			}
		});
	}

	// ----- a window of Windows' own File Explorer

	// What `list` names was opened in the front window of File Explorer, out of the folder it shows: it goes there itself.
	internal static bool GoOn(nint window, IntPtr list, out string why)
	{
		for (int tries = 1; ; tries++)
		{
			bool went = GoOn(window, list, out why, out bool busy);
			if (went || !busy || tries == 10)
			{
				why += tries > 1 ? $", asked {tries} times" : "";
				return went;
			}
			Thread.Sleep(tries < 5 ? 10 : 30);   // (that window is still at its double click)
		}
	}

	// RPC_E_CANTCALLOUT_ININPUTSYNCCALL, RPC_E_SERVERCALL_RETRYLATER, RPC_E_CALL_REJECTED
	private static bool IsBusy(int hr) => hr is unchecked((int)0x8001010D) or unchecked((int)0x8001010A) or unchecked((int)0x80010001);

	private static bool GoOn(nint window, IntPtr list, out string why, out bool busy)
	{
		busy = false;
		why = "not in the list";
		nint tab = FindWindowEx(window, 0, "ShellTabWindowClass", null);   // (the first is the one in front)
		IShellWindows? all = Activator.CreateInstance(Type.GetTypeFromCLSID(Windows)!) as IShellWindows;
		if (all == null || all.GetCount(out int n) < 0)
		{
			why = "no list";
			return false;
		}
		Guid top = typeof(IShellBrowser).GUID, service = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");   // SID_STopLevelBrowser
		for (int i = 0; i < n; i++)
		{
			int hr = all.Item(i, out object? one);
			IntPtr p = IntPtr.Zero;
			if (hr != 0 || one is not IServiceProvider ask || (hr = ask.QueryService(ref service, ref top, out p)) < 0 || p == IntPtr.Zero)
			{
				busy |= IsBusy(hr);
				why += $", {i + 1} of {n}: 0x{hr:X8}{(one == null ? " none" : "")}";
				continue;
			}
			try
			{
				IShellBrowser b = (IShellBrowser)Marshal.GetObjectForIUnknown(p);
				if ((hr = b.GetWindow(out IntPtr h)) < 0 || h != tab && h != window)
				{
					busy |= IsBusy(hr);
					why += $", {i + 1} of {n}: 0x{hr:X8} {h:X} not {tab:X}";
					continue;
				}
				if ((hr = b.QueryActiveShellView(out IShellView? view)) < 0 || view is not IFolderView folder)
				{
					busy = IsBusy(hr);
					why = $"no view, 0x{hr:X8}";
					return false;
				}
				Guid unknown = new Guid("00000000-0000-0000-C000-000000000046");
				if ((hr = folder.GetFolder(ref unknown, out object at)) < 0 || (hr = SHGetIDListFromObject(at, out IntPtr here)) < 0)
				{
					busy = IsBusy(hr);
					why = $"no folder, 0x{hr:X8}";
					return false;
				}
				bool parent = ILIsParent(here, list, true);   // directly in it
				Marshal.FreeCoTaskMem(here);
				if (!parent)
				{
					why = "from elsewhere";
					return false;
				}
				hr = b.BrowseObject(list, 1u);   // SBSP_SAMEBROWSER
				busy = IsBusy(hr);
				why = $"0x{hr:X8}";
				return hr >= 0;
			}
			finally
			{
				Marshal.Release(p);
			}
		}
		return false;
	}

	internal static byte[]? Bytes(IntPtr list)
	{
		if (list == IntPtr.Zero)
		{
			return null;
		}
		byte[] b = new byte[ILGetSize(list)];
		Marshal.Copy(list, b, 0, b.Length);
		return b;
	}

	internal static string? NameOf(IntPtr list)
	{
		foreach (uint kind in new[] { 0x80058000u, 0x80028000u })   // SIGDN_FILESYSPATH, SIGDN_DESKTOPABSOLUTEPARSING
		{
			if (list != IntPtr.Zero && SHGetNameFromIDList(list, kind, out IntPtr p) >= 0 && p != IntPtr.Zero)
			{
				string s = Marshal.PtrToStringUni(p) ?? "";
				Marshal.FreeCoTaskMem(p);
				if (s.Length > 0)
				{
					return s;
				}
			}
		}
		return null;
	}

	[DllImport("shell32.dll")]
	private static extern uint ILGetSize(IntPtr list);

	[DllImport("shell32.dll")]
	internal static extern IntPtr ILCombine(IntPtr folder, IntPtr child);

	[DllImport("shell32.dll")]
	private static extern bool ILIsParent(IntPtr folder, IntPtr child, bool directly);

	[DllImport("shell32.dll")]
	private static extern int SHGetNameFromIDList(IntPtr list, uint kind, out IntPtr name);

	[DllImport("shell32.dll")]
	private static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object item, out IntPtr list);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint FindWindowEx(nint parent, nint after, string kind, string? name);

	[DllImport("user32.dll")]
	private static extern int GetWindowThreadProcessId(nint window, out int process);

	[ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellWindows
	{
		void _GetTypeInfoCount();

		void _GetTypeInfo();

		void _GetIDsOfNames();

		void _Invoke();

		[PreserveSig] int GetCount(out int count);

		[PreserveSig] int Item([MarshalAs(UnmanagedType.Struct)] object index, [MarshalAs(UnmanagedType.IDispatch)] out object? window);

		void _NewEnum();

		[PreserveSig] int Register([MarshalAs(UnmanagedType.IDispatch)] object window, int h, int kind, out int cookie);

		[PreserveSig] int RegisterPending(int thread, [MarshalAs(UnmanagedType.Struct)] ref object place, [MarshalAs(UnmanagedType.Struct)] ref object root, int kind, out int cookie);

		[PreserveSig] int Revoke(int cookie);

		[PreserveSig] int OnNavigate(int cookie, [MarshalAs(UnmanagedType.Struct)] ref object place);
	}

	[ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IFolderView
	{
		void _GetCurrentViewMode();

		void _SetCurrentViewMode();

		[PreserveSig] int GetFolder(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object folder);
	}

	[ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	internal interface IServiceProvider
	{
		[PreserveSig] int QueryService(ref Guid service, ref Guid iid, out IntPtr found);
	}

	// (Windows asks for this one first)
	[ComImport, Guid("0002DF05-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	internal interface IWebBrowserApp
	{
		[PreserveSig] int GetTypeInfoCount(out uint count);

		[PreserveSig] int GetTypeInfo(uint which, uint language, out IntPtr info);

		[PreserveSig] int GetIDsOfNames(ref Guid none, IntPtr names, uint count, uint language, IntPtr ids);

		[PreserveSig] int Invoke(int id, ref Guid none, uint language, ushort flags, IntPtr given, IntPtr answer, IntPtr trouble, IntPtr wrong);

		[PreserveSig] int GoBack();

		[PreserveSig] int GoForward();

		[PreserveSig] int GoHome();

		[PreserveSig] int GoSearch();

		[PreserveSig] int Navigate(IntPtr url, IntPtr flags, IntPtr frame, IntPtr data, IntPtr headers);

		[PreserveSig] int Refresh();

		[PreserveSig] int Refresh2(IntPtr level);

		[PreserveSig] int Stop();

		[PreserveSig] int GetApplication(out IntPtr it);

		[PreserveSig] int GetParent(out IntPtr it);

		[PreserveSig] int GetContainer(out IntPtr it);

		[PreserveSig] int GetDocument(out IntPtr it);

		[PreserveSig] int GetTopLevelContainer(out short yes);

		[PreserveSig] int GetKind(out IntPtr text);

		[PreserveSig] int GetLeft(out int at);

		[PreserveSig] int PutLeft(int at);

		[PreserveSig] int GetTop(out int at);

		[PreserveSig] int PutTop(int at);

		[PreserveSig] int GetWidth(out int at);

		[PreserveSig] int PutWidth(int at);

		[PreserveSig] int GetHeight(out int at);

		[PreserveSig] int PutHeight(int at);

		[PreserveSig] int GetLocationName(out IntPtr text);

		[PreserveSig] int GetLocationUrl(out IntPtr text);

		[PreserveSig] int GetBusy(out short yes);

		[PreserveSig] int Quit();

		[PreserveSig] int ClientToWindow(IntPtr x, IntPtr y);

		[PreserveSig] int PutProperty(IntPtr name, IntPtr value);

		[PreserveSig] int GetProperty(IntPtr name, IntPtr value);

		[PreserveSig] int GetName(out IntPtr text);

		[PreserveSig] int GetHwnd(out nint h);

		[PreserveSig] int GetFullName(out IntPtr text);

		[PreserveSig] int GetPath(out IntPtr text);

		[PreserveSig] int GetVisible(out short yes);

		[PreserveSig] int PutVisible(short yes);

		[PreserveSig] int GetStatusBar(out short yes);

		[PreserveSig] int PutStatusBar(short yes);

		[PreserveSig] int GetStatusText(out IntPtr text);

		[PreserveSig] int PutStatusText(IntPtr text);

		[PreserveSig] int GetToolBar(out int yes);

		[PreserveSig] int PutToolBar(int yes);

		[PreserveSig] int GetMenuBar(out short yes);

		[PreserveSig] int PutMenuBar(short yes);

		[PreserveSig] int GetFullScreen(out short yes);

		[PreserveSig] int PutFullScreen(short yes);
	}

	[ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	internal interface IShellView
	{
		[PreserveSig] int GetWindow(out IntPtr h);

		[PreserveSig] int ContextSensitiveHelp(int enter);

		[PreserveSig] int TranslateAccelerator(IntPtr message);

		[PreserveSig] int EnableModeless(int on);

		[PreserveSig] int UIActivate(uint state);

		[PreserveSig] int Refresh();

		[PreserveSig] int CreateViewWindow(IntPtr before, IntPtr settings, IntPtr browser, IntPtr at, out IntPtr h);

		[PreserveSig] int DestroyViewWindow();

		[PreserveSig] int GetCurrentInfo(IntPtr settings);

		[PreserveSig] int AddPropertySheetPages(uint reserved, IntPtr add, IntPtr l);

		[PreserveSig] int SaveViewState();

		[PreserveSig] int SelectItem(IntPtr child, uint flags);

		[PreserveSig] int GetItemObject(uint what, ref Guid iid, out IntPtr made);
	}

	[ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	internal interface IShellBrowser
	{
		[PreserveSig] int GetWindow(out IntPtr h);

		[PreserveSig] int ContextSensitiveHelp(int enter);

		[PreserveSig] int InsertMenusSB(IntPtr menu, IntPtr widths);

		[PreserveSig] int SetMenuSB(IntPtr menu, IntPtr ole, IntPtr h);

		[PreserveSig] int RemoveMenusSB(IntPtr menu);

		[PreserveSig] int SetStatusTextSB(IntPtr text);

		[PreserveSig] int EnableModelessSB(int on);

		[PreserveSig] int TranslateAcceleratorSB(IntPtr message, ushort id);

		[PreserveSig] int BrowseObject(IntPtr list, uint flags);

		[PreserveSig] int GetViewStateStream(uint mode, out IntPtr stream);

		[PreserveSig] int GetControlWindow(uint id, out IntPtr h);

		[PreserveSig] int SendControlMsg(uint id, uint message, IntPtr w, IntPtr l, IntPtr answer);

		[PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.Interface)] out IShellView? view);

		[PreserveSig] int OnViewWindowActive([MarshalAs(UnmanagedType.Interface)] IShellView? view);

		[PreserveSig] int SetToolbarItems(IntPtr buttons, uint count, uint flags);
	}
}

// The folder window as others see it: it can say where it is and be told what to choose, no more. (Public, and of its own:
// Windows takes nothing else into its list.)
[ComVisible(true)]
[ClassInterface(ClassInterfaceType.AutoDispatch)]
public sealed class FilesShownWindow : FilesShown.IServiceProvider, FilesShown.IShellBrowser, FilesShown.IShellView, FilesShown.IWebBrowserApp, ICustomQueryInterface
{
	CustomQueryInterfaceResult ICustomQueryInterface.GetInterface(ref Guid iid, out IntPtr found)
	{
		found = IntPtr.Zero;
		if (FilesShown.Heard is { } heard)
		{
			lock (heard)
			{
				heard.Add("face " + iid);
			}
		}
		return CustomQueryInterfaceResult.NotHandled;
	}

	private const int No = unchecked((int)0x80004001);   // E_NOTIMPL

	internal readonly ManualResetEventSlim Asked = new ManualResetEventSlim();

	private readonly byte[] _folder;

	private readonly nint _window;

	private readonly List<string> _names = new List<string>();

	internal FilesShownWindow(byte[] folder, nint window) => (_folder, _window) = (folder, window);

	internal List<string> Names()
	{
		lock (_names)
		{
			return new List<string>(_names);
		}
	}

	int FilesShown.IServiceProvider.QueryService(ref Guid service, ref Guid iid, out IntPtr found)
	{
		if (FilesShown.Heard is { } heard)
		{
			lock (heard)
			{
				heard.Add($"service {service} {iid}");
			}
		}
		IntPtr own = Marshal.GetIUnknownForObject(this);
		int hr = Marshal.QueryInterface(own, in iid, out found);
		Marshal.Release(own);
		return hr;
	}

	int FilesShown.IShellBrowser.GetWindow(out IntPtr h)
	{
		h = _window;
		return 0;
	}

	int FilesShown.IShellBrowser.QueryActiveShellView(out FilesShown.IShellView? view)
	{
		view = this;
		return 0;
	}

	int FilesShown.IWebBrowserApp.GetTypeInfoCount(out uint count)
	{
		count = 0;
		return 0;
	}

	int FilesShown.IWebBrowserApp.GetTypeInfo(uint which, uint language, out IntPtr info)
	{
		info = IntPtr.Zero;
		return No;
	}

	int FilesShown.IWebBrowserApp.GetIDsOfNames(ref Guid none, IntPtr names, uint count, uint language, IntPtr ids) => No;

	int FilesShown.IWebBrowserApp.Invoke(int id, ref Guid none, uint language, ushort flags, IntPtr given, IntPtr answer, IntPtr trouble, IntPtr wrong) => No;

	int FilesShown.IWebBrowserApp.GoBack() => No;

	int FilesShown.IWebBrowserApp.GoForward() => No;

	int FilesShown.IWebBrowserApp.GoHome() => No;

	int FilesShown.IWebBrowserApp.GoSearch() => No;

	int FilesShown.IWebBrowserApp.Navigate(IntPtr url, IntPtr flags, IntPtr frame, IntPtr data, IntPtr headers) => No;

	int FilesShown.IWebBrowserApp.Refresh() => No;

	int FilesShown.IWebBrowserApp.Refresh2(IntPtr level) => No;

	int FilesShown.IWebBrowserApp.Stop() => No;

	int FilesShown.IWebBrowserApp.GetApplication(out IntPtr it)
	{
		it = IntPtr.Zero;
		return No;
	}

	int FilesShown.IWebBrowserApp.GetParent(out IntPtr it)
	{
		it = IntPtr.Zero;
		return No;
	}

	int FilesShown.IWebBrowserApp.GetContainer(out IntPtr it)
	{
		it = IntPtr.Zero;
		return No;
	}

	int FilesShown.IWebBrowserApp.GetDocument(out IntPtr it)
	{
		it = Marshal.GetIDispatchForObject(this);   // (what it shows, and who can be told what to choose, is this one too)
		return 0;
	}

	int FilesShown.IWebBrowserApp.GetTopLevelContainer(out short yes)
	{
		yes = -1;
		return 0;
	}

	int FilesShown.IWebBrowserApp.GetKind(out IntPtr text)
	{
		text = IntPtr.Zero;
		return No;
	}

	int FilesShown.IWebBrowserApp.GetLeft(out int at)
	{
		at = 0;
		return 0;
	}

	int FilesShown.IWebBrowserApp.PutLeft(int at) => No;

	int FilesShown.IWebBrowserApp.GetTop(out int at)
	{
		at = 0;
		return 0;
	}

	int FilesShown.IWebBrowserApp.PutTop(int at) => No;

	int FilesShown.IWebBrowserApp.GetWidth(out int at)
	{
		at = 0;
		return 0;
	}

	int FilesShown.IWebBrowserApp.PutWidth(int at) => No;

	int FilesShown.IWebBrowserApp.GetHeight(out int at)
	{
		at = 0;
		return 0;
	}

	int FilesShown.IWebBrowserApp.PutHeight(int at) => No;

	int FilesShown.IWebBrowserApp.GetLocationName(out IntPtr text)
	{
		text = IntPtr.Zero;
		return No;
	}

	int FilesShown.IWebBrowserApp.GetLocationUrl(out IntPtr text)
	{
		text = IntPtr.Zero;
		return No;
	}

	int FilesShown.IWebBrowserApp.GetBusy(out short yes)
	{
		yes = 0;
		return 0;
	}

	int FilesShown.IWebBrowserApp.Quit() => No;

	int FilesShown.IWebBrowserApp.ClientToWindow(IntPtr x, IntPtr y) => No;

	int FilesShown.IWebBrowserApp.PutProperty(IntPtr name, IntPtr value) => No;

	int FilesShown.IWebBrowserApp.GetProperty(IntPtr name, IntPtr value) => No;

	int FilesShown.IWebBrowserApp.GetName(out IntPtr text)
	{
		text = IntPtr.Zero;
		return No;
	}

	int FilesShown.IWebBrowserApp.GetHwnd(out nint h)
	{
		h = _window;
		return 0;
	}

	int FilesShown.IWebBrowserApp.GetFullName(out IntPtr text)
	{
		text = IntPtr.Zero;
		return No;
	}

	int FilesShown.IWebBrowserApp.GetPath(out IntPtr text)
	{
		text = IntPtr.Zero;
		return No;
	}

	int FilesShown.IWebBrowserApp.GetVisible(out short yes)
	{
		yes = -1;
		return 0;
	}

	int FilesShown.IWebBrowserApp.PutVisible(short yes) => 0;

	int FilesShown.IWebBrowserApp.GetStatusBar(out short yes)
	{
		yes = 0;
		return 0;
	}

	int FilesShown.IWebBrowserApp.PutStatusBar(short yes) => No;

	int FilesShown.IWebBrowserApp.GetStatusText(out IntPtr text)
	{
		text = IntPtr.Zero;
		return No;
	}

	int FilesShown.IWebBrowserApp.PutStatusText(IntPtr text) => No;

	int FilesShown.IWebBrowserApp.GetToolBar(out int yes)
	{
		yes = 0;
		return 0;
	}

	int FilesShown.IWebBrowserApp.PutToolBar(int yes) => No;

	int FilesShown.IWebBrowserApp.GetMenuBar(out short yes)
	{
		yes = 0;
		return 0;
	}

	int FilesShown.IWebBrowserApp.PutMenuBar(short yes) => No;

	int FilesShown.IWebBrowserApp.GetFullScreen(out short yes)
	{
		yes = 0;
		return 0;
	}

	int FilesShown.IWebBrowserApp.PutFullScreen(short yes) => No;

	int FilesShown.IShellBrowser.ContextSensitiveHelp(int enter) => No;

	int FilesShown.IShellBrowser.InsertMenusSB(IntPtr menu, IntPtr widths) => No;

	int FilesShown.IShellBrowser.SetMenuSB(IntPtr menu, IntPtr ole, IntPtr h) => No;

	int FilesShown.IShellBrowser.RemoveMenusSB(IntPtr menu) => No;

	int FilesShown.IShellBrowser.SetStatusTextSB(IntPtr text) => No;

	int FilesShown.IShellBrowser.EnableModelessSB(int on) => No;

	int FilesShown.IShellBrowser.TranslateAcceleratorSB(IntPtr message, ushort id) => No;

	int FilesShown.IShellBrowser.BrowseObject(IntPtr list, uint flags) => No;

	int FilesShown.IShellBrowser.GetViewStateStream(uint mode, out IntPtr stream)
	{
		stream = IntPtr.Zero;
		return No;
	}

	int FilesShown.IShellBrowser.GetControlWindow(uint id, out IntPtr h)
	{
		h = IntPtr.Zero;
		return No;
	}

	int FilesShown.IShellBrowser.SendControlMsg(uint id, uint message, IntPtr w, IntPtr l, IntPtr answer) => No;

	int FilesShown.IShellBrowser.OnViewWindowActive(FilesShown.IShellView? view) => No;

	int FilesShown.IShellBrowser.SetToolbarItems(IntPtr buttons, uint count, uint flags) => No;

	int FilesShown.IShellView.GetWindow(out IntPtr h)
	{
		h = _window;
		return 0;
	}

	int FilesShown.IShellView.ContextSensitiveHelp(int enter) => No;

	int FilesShown.IShellView.TranslateAccelerator(IntPtr message) => 1;

	int FilesShown.IShellView.EnableModeless(int on) => No;

	int FilesShown.IShellView.UIActivate(uint state) => 0;

	int FilesShown.IShellView.Refresh() => 0;

	int FilesShown.IShellView.CreateViewWindow(IntPtr before, IntPtr settings, IntPtr browser, IntPtr at, out IntPtr h)
	{
		h = IntPtr.Zero;
		return No;
	}

	int FilesShown.IShellView.DestroyViewWindow() => No;

	int FilesShown.IShellView.GetCurrentInfo(IntPtr settings) => No;

	int FilesShown.IShellView.AddPropertySheetPages(uint reserved, IntPtr add, IntPtr l) => No;

	int FilesShown.IShellView.SaveViewState() => 0;

	int FilesShown.IShellView.SelectItem(IntPtr child, uint flags)
	{
		if (child != IntPtr.Zero && (flags & 1u) != 0)   // SVSI_SELECT
		{
			IntPtr folder = Marshal.AllocCoTaskMem(_folder.Length), whole = IntPtr.Zero;
			try
			{
				Marshal.Copy(_folder, 0, folder, _folder.Length);
				whole = FilesShown.ILCombine(folder, child);
				if (FilesShown.NameOf(whole) is { Length: > 0 } name)
				{
					lock (_names)
					{
						if (_names.Count < 1000)
						{
							_names.Add(name);
						}
					}
					Asked.Set();
				}
			}
			finally
			{
				Marshal.FreeCoTaskMem(folder);
				if (whole != IntPtr.Zero)
				{
					Marshal.FreeCoTaskMem(whole);
				}
			}
		}
		return 0;
	}

	int FilesShown.IShellView.GetItemObject(uint what, ref Guid iid, out IntPtr made)
	{
		made = IntPtr.Zero;
		return No;
	}
}
