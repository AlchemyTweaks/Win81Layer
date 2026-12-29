using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Win81Layer;

// The desktop icon under a right-click and everything the menu acts on: all selected icons when it is one of them.
internal sealed record DesktopPick(string Path, bool IsDir, System.Collections.Generic.IReadOnlyList<string> All);

internal static class DesktopView
{
	internal const uint FlagAutoArrange = 1u;

	internal const uint FlagSnapToGrid = 4u;

	internal const uint FlagNoIcons = 0x1000u;

	private static uint _flags;

	// The desktop's folder flags as last read (refreshed together with GetState).
	internal static uint Flags => Volatile.Read(ref _flags);

	private static readonly object StateGate = new object();

	private static (int iconSize, uint sortPid, bool ok) _cachedState;

	private static long _cachedStateAtMs;

	private static int _stateRefreshPending;

	[ComImport]
	[Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellWindows
	{
		void _GetTypeInfoCount();

		void _GetTypeInfo();

		void _GetIDsOfNames();

		void _Invoke();

		[PreserveSig]
		int GetCount(out int count);

		[PreserveSig]
		int Item([MarshalAs(UnmanagedType.Struct)] object index, [MarshalAs(UnmanagedType.IDispatch)] out object? window);

		void _NewEnum();

		void _Register();

		void _RegisterPending();

		void _Revoke();

		void _OnNavigate();

		void _OnActivated();

		[PreserveSig]
		int FindWindowSW(ref object pvarLoc, ref object pvarLocRoot, int swClass, out int pHWND, int swfwOptions, [MarshalAs(UnmanagedType.IDispatch)] out object ppdispOut);
	}

	[ComImport]
	[Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IServiceProvider
	{
		[PreserveSig]
		int QueryService(ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppvObject);
	}

	[ComImport]
	[Guid("000214E2-0000-0000-C000-000000000046")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellBrowser
	{
		[PreserveSig]
		int GetWindow(out nint window);

		void _ContextSensitiveHelp();

		void _InsertMenusSB();

		void _SetMenuSB();

		void _RemoveMenusSB();

		void _SetStatusTextSB();

		void _EnableModelessSB();

		void _TranslateAcceleratorSB();

		void _BrowseObject();

		void _GetViewStateStream();

		void _GetControlWindow();

		void _SendControlMsg();

		[PreserveSig]
		int QueryActiveShellView([MarshalAs(UnmanagedType.Interface)] out object ppshv);
	}

	[ComImport]
	[Guid("1AF3A467-214F-4298-908E-06B03E0B39F9")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IFolderView2
	{
		void _GetCurrentViewMode();

		void _SetCurrentViewMode();

		void _GetFolder();

		[PreserveSig]
		int Item(int index, out nint pidl);

		[PreserveSig]
		int ItemCount(uint flags, out int count);

		void _Items();

		void _GetSelectionMarkedItem();

		void _GetFocusedItem();

		[PreserveSig]
		int GetItemPosition(nint pidl, out System.Drawing.Point at);

		[PreserveSig]
		int GetSpacing(out System.Drawing.Point size);

		void _GetDefaultSpacing();

		void _GetAutoArrange();

		[PreserveSig]
		int SelectItem(int index, uint flags);

		void _SelectAndPositionItems();

		void _SetGroupBy();

		void _GetGroupBy();

		void _SetViewProperty();

		void _GetViewProperty();

		void _SetTileViewProperties();

		void _SetExtendedTileViewProperties();

		void _SetText();

		[PreserveSig]
		int SetCurrentFolderFlags(uint mask, uint flags);

		[PreserveSig]
		int GetCurrentFolderFlags(out uint flags);

		void _GetSortColumnCount();

		[PreserveSig]
		int SetSortColumns([MarshalAs(UnmanagedType.LPArray)] SORTCOLUMN[] rgSortColumns, int cColumns);

		[PreserveSig]
		int GetSortColumns([Out][MarshalAs(UnmanagedType.LPArray)] SORTCOLUMN[] rgSortColumns, int cColumns);

		[PreserveSig]
		int GetItem(int index, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out object? item);

		void _GetVisibleItem();

		void _GetSelectedItem();

		[PreserveSig]
		int GetSelection([MarshalAs(UnmanagedType.Bool)] bool noneMeansFolder, out IShellItemArray? items);

		void _GetSelectionState();

		void _InvokeVerbOnSelection();

		[PreserveSig]
		int SetViewModeAndIconSize(uint uViewMode, int iImageSize);

		[PreserveSig]
		int GetViewModeAndIconSize(out uint puViewMode, out int piImageSize);
	}

	[ComImport]
	[Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellItem
	{
		void _BindToHandler();

		void _GetParent();

		[PreserveSig]
		int GetDisplayName(uint form, out nint name);
	}

	[ComImport]
	[Guid("B63EA76D-1F85-456F-A19C-48159EFA858B")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellItemArray
	{
		void _BindToHandler();

		void _GetPropertyStore();

		void _GetPropertyDescriptionList();

		void _GetAttributes();

		[PreserveSig]
		int GetCount(out uint count);

		[PreserveSig]
		int GetItemAt(uint index, out IShellItem? item);
	}

	private const uint NameNormal = 0u;

	private const uint NameParsing = 0x80028000u;

	private static string? NameOf(IShellItem item, uint form)
	{
		if (item.GetDisplayName(form, out nint text) != 0 || text == IntPtr.Zero)
		{
			return null;
		}
		try
		{
			return Marshal.PtrToStringUni(text);
		}
		finally
		{
			Marshal.FreeCoTaskMem(text);
		}
	}

	// A file or folder that really lies on the desktop, or a system item ("shell:::{...}"). Anything else (the user's folder
	// shown by its path, a library) is null, because Delete and Rename act on the answer.
	private static string? PathOf(IShellItem? item)
	{
		string? name = item == null ? null : NameOf(item, NameParsing);
		if (string.IsNullOrEmpty(name))
		{
			return null;
		}
		if (name.StartsWith("::{", StringComparison.Ordinal))
		{
			return "shell:" + name;
		}
		string? parent = System.IO.Path.GetDirectoryName(name);
		return DesktopShell.IsDesktopFolder(parent) ? name : null;
	}

	// The icon at a place in the desktop's own list, checked against the label the click saw. Exact also when two files show
	// the same name. All is empty when the selection holds something the launcher's menu must not act on (then Windows shows
	// its own menu). select: mark the icon as Windows does on a right-click. Call on an STA thread, never the UI thread.
	internal static DesktopPick? Pick(int index, string label, bool select = true)
	{
		if (index < 0)
		{
			return null;
		}
		IFolderView2? view = GetDesktopView();
		Guid id = typeof(IShellItem).GUID;
		if (view == null || view.GetItem(index, ref id, out object? raw) != 0 || raw is not IShellItem item || NameOf(item, NameNormal) != label)
		{
			return null;
		}
		string? path = PathOf(item);
		if (path == null)
		{
			return null;
		}
		System.Collections.Generic.List<string?> chosen = new System.Collections.Generic.List<string?>();
		if (view.GetSelection(false, out IShellItemArray? items) == 0 && items != null && items.GetCount(out uint count) == 0)
		{
			for (uint i = 0u; i < count; i++)
			{
				chosen.Add(items.GetItemAt(i, out IShellItem? one) == 0 ? PathOf(one) : null);
			}
		}
		if (chosen.Count < 2 || !chosen.Contains(path))
		{
			if (select && !(chosen.Count == 1 && chosen[0] == path))
			{
				view.SelectItem(index, 0x15u);   // select + deselect others + focus
			}
			return new DesktopPick(path, System.IO.Directory.Exists(path), new string[] { path });
		}
		bool files = chosen.TrueForAll(p => p != null && !DesktopShell.IsSystemItem(p));
		chosen.Remove(path);
		chosen.Insert(0, path);   // the clicked one names the archive
		return new DesktopPick(path, System.IO.Directory.Exists(path), files ? chosen.ConvertAll(p => p!) : new System.Collections.Generic.List<string>());
	}

	// The files chosen in an Explorer window (the tab in front of it) or on the desktop, by their paths; empty: none, or
	// things that are no files. `done` runs on the worker.
	internal static void Chosen(nint top, int waitMs, Action<System.Collections.Generic.IReadOnlyList<string>> done)
	{
		RunSta("Quick look", delegate
		{
			System.Collections.Generic.List<string> paths = new System.Collections.Generic.List<string>();
			try
			{
				if (waitMs > 0)
				{
					Thread.Sleep(waitMs);
				}
				if (ViewOf(top) is { } view && view.GetSelection(false, out IShellItemArray? items) == 0 && items != null && items.GetCount(out uint count) == 0)
				{
					for (uint i = 0u; i < Math.Min(count, 500u); i++)
					{
						if (items.GetItemAt(i, out IShellItem? one) == 0 && one != null && NameOf(one, NameFile) is { Length: > 0 } path)
						{
							paths.Add(path);
						}
					}
				}
			}
			finally
			{
				done(paths);
			}
		});
	}

	private const uint NameFile = 0x80058000u;

	private static IFolderView2? ViewOf(nint top)
	{
		nint tab = FindWindowExW(top, 0, "ShellTabWindowClass", null);   // (the first is the one in front)
		if (tab == 0 && FindWindowExW(top, 0, "SHELLDLL_DefView", null) != 0)
		{
			return GetDesktopView();
		}
		if (!Ready || Type.GetTypeFromCLSID(CLSID_ShellWindows) is not { } t || Activator.CreateInstance(t) is not IShellWindows windows || windows.GetCount(out int n) != 0)
		{
			return null;
		}
		Guid service = SID_STopLevelBrowser, kind = IID_IShellBrowser;
		for (int i = 0; i < n; i++)
		{
			if (windows.Item(i, out object? one) == 0 && one is IServiceProvider sp && sp.QueryService(ref service, ref kind, out object found) == 0 && found is IShellBrowser browser
				&& browser.GetWindow(out nint own) == 0 && (own == tab || own == top) && browser.QueryActiveShellView(out object view) == 0)
			{
				return view as IFolderView2;
			}
		}
		return null;
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint FindWindowExW(nint parent, nint after, string kind, string? name);

	// Where the icons lie, in screen pixels, each with the whole cell it takes; `done` runs on the worker.
	internal static void IconPlaces(Action<System.Collections.Generic.IReadOnlyList<System.Drawing.Rectangle>> done)
	{
		RunSta("Desktop icons", delegate
		{
			System.Collections.Generic.List<System.Drawing.Rectangle> list = new System.Collections.Generic.List<System.Drawing.Rectangle>();
			if (GetDesktopView() is { } view && view.ItemCount(2u, out int count) == 0 && view.GetSpacing(out System.Drawing.Point cell) >= 0 && (view.GetCurrentFolderFlags(out uint flags) != 0 || (flags & FlagNoIcons) == 0))
			{
				System.Drawing.Rectangle all = System.Windows.Forms.SystemInformation.VirtualScreen;
				for (int i = 0; i < Math.Min(count, 400); i++)
				{
					if (view.Item(i, out nint pidl) != 0 || pidl == IntPtr.Zero)
					{
						continue;
					}
					try
					{
						if (view.GetItemPosition(pidl, out System.Drawing.Point at) == 0)
						{
							list.Add(new System.Drawing.Rectangle(all.X + at.X, all.Y + at.Y, Math.Clamp(cell.X, 32, 300), Math.Clamp(cell.Y, 32, 300)));
						}
					}
					finally
					{
						Marshal.FreeCoTaskMem(pidl);
					}
				}
			}
			done(list);
		});
	}

	internal static int Count()
	{
		return GetDesktopView() is { } view && view.ItemCount(2u, out int count) == 0 ? count : 0;
	}

	// QA: the label shown at a place in the desktop's list.
	internal static string? LabelAt(int index)
	{
		Guid id = typeof(IShellItem).GUID;
		return GetDesktopView() is { } view && view.GetItem(index, ref id, out object? raw) == 0 && raw is IShellItem item ? NameOf(item, NameNormal) : null;
	}

	internal static void SetFlag(uint flag, bool on)
	{
		uint now = Volatile.Read(ref _flags);
		Volatile.Write(ref _flags, on ? now | flag : now & ~flag);
		RunSta("Desktop flags", delegate
		{
			GetDesktopView()?.SetCurrentFolderFlags(flag, on ? flag : 0u);
		});
	}

	internal const int IconLarge = 96;

	internal const int IconMedium = 48;

	internal const int IconSmall = 32;

	private const uint FVM_ICON = 1u;

	private static readonly Guid Storage = new Guid("B725F130-47EF-101A-A5F1-02608C9EEBAC");

	private static readonly Guid CLSID_ShellWindows = new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39");

	private static readonly Guid SID_STopLevelBrowser = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");

	private static readonly Guid IID_IShellBrowser = new Guid("000214E2-0000-0000-C000-000000000046");

	private const int SWC_DESKTOP = 8;

	private const int SWFO_NEEDDISPATCH = 1;

	private const int CSIDL_DESKTOP = 0;

	internal static PROPERTYKEY PkName => new PROPERTYKEY
	{
		fmtid = Storage,
		pid = 10u
	};

	internal static PROPERTYKEY PkSize => new PROPERTYKEY
	{
		fmtid = Storage,
		pid = 12u
	};

	internal static PROPERTYKEY PkType => new PROPERTYKEY
	{
		fmtid = Storage,
		pid = 4u
	};

	internal static PROPERTYKEY PkDateModified => new PROPERTYKEY
	{
		fmtid = Storage,
		pid = 14u
	};

	internal static void SetIconSize(int px)
	{
		lock (StateGate)
		{
			_cachedState = (px, _cachedState.sortPid, true);
			_cachedStateAtMs = Environment.TickCount64;
		}
		RunSta("Desktop SetIconSize", delegate
		{
			GetDesktopView()?.SetViewModeAndIconSize(1u, px);
		});
	}

	internal static (int iconSize, uint sortPid, bool ok) GetState()
	{
		(int iconSize, uint sortPid, bool ok) state;
		lock (StateGate)
		{
			state = _cachedState;
		}
		RefreshStateAsync();
		return state;
	}

	internal static void Warm()
	{
		Thread wait = new Thread(delegate()
		{
			if (WaitReady(180000))
			{
				RefreshStateAsync();
			}
		})
		{
			IsBackground = true,
			Name = "DesktopViewWait",
			Priority = ThreadPriority.BelowNormal
		};
		wait.Start();
	}

	private static void RefreshStateAsync()
	{
		lock (StateGate)
		{
			if (_cachedState.ok && Environment.TickCount64 - _cachedStateAtMs < 750L)
			{
				return;
			}
		}
		if (Interlocked.Exchange(ref _stateRefreshPending, 1) != 0)
		{
			return;
		}
		Thread thread = new Thread(delegate()
		{
			try
			{
				var state = QueryState();
				lock (StateGate)
				{
					_cachedState = state;
					_cachedStateAtMs = Environment.TickCount64;
				}
			}
			finally
			{
				Interlocked.Exchange(ref _stateRefreshPending, 0);
			}
		})
		{
			IsBackground = true,
			Name = "DesktopViewState",
			Priority = ThreadPriority.BelowNormal
		};
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
	}

	private static (int iconSize, uint sortPid, bool ok) QueryState()
	{
		try
		{
			IFolderView2 fv = GetDesktopView();
			if (fv == null)
			{
				return (iconSize: 0, sortPid: 0u, ok: false);
			}
			fv.GetViewModeAndIconSize(out var _, out var size);
			if (fv.GetCurrentFolderFlags(out uint flags) == 0)
			{
				Volatile.Write(ref _flags, flags);
			}
			uint pid = 0u;
			SORTCOLUMN[] cols = new SORTCOLUMN[1];
			if (fv.GetSortColumns(cols, 1) == 0)
			{
				pid = cols[0].propkey.pid;
			}
			return (iconSize: size, sortPid: pid, ok: true);
		}
		catch (Exception ex)
		{
			Logger.Log("Desktop GetState failed: " + ex.Message);
			return (iconSize: 0, sortPid: 0u, ok: false);
		}
	}

	internal static void SortBy(PROPERTYKEY key, bool ascending)
	{
		lock (StateGate)
		{
			_cachedState = (_cachedState.iconSize, key.pid, true);
			_cachedStateAtMs = Environment.TickCount64;
		}
		RunSta("Desktop SortBy", delegate
		{
			IFolderView2 fv = GetDesktopView();
			if (fv == null)
			{
				return;
			}
			SORTCOLUMN col = new SORTCOLUMN
			{
				propkey = key,
				direction = (ascending ? 1 : (-1))
			};
			fv.SetSortColumns(new SORTCOLUMN[1] { col }, 1);
		});
	}

	private static void RunSta(string operation, Action action)
	{
		Thread thread = new Thread(delegate()
		{
			try
			{
				WaitReady(20000);
				action();
			}
			catch (Exception ex)
			{
				Logger.Log(operation + " failed: " + ex.Message);
			}
		})
		{
			IsBackground = true,
			Name = operation.Replace(" ", ""),
			Priority = ThreadPriority.AboveNormal
		};
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
	}

	// ----- when Explorer may be asked
	//
	// Windows keeps the list of folder windows, the desktop among them, in Explorer. Asked for before Explorer has put it up,
	// Windows starts a stand-in for it (rundll32), the desktop signs in there and is gone with it a moment later: for the whole
	// session nobody finds the desktop's icons again. So nothing here asks before Explorer's desktop has stood for a while.

	private const long ExplorerAgeMs = 12000L;

	private const long StandsForMs = 3000L;

	private static readonly object ReadyGate = new object();

	private static uint _readyPid;

	private static uint _seenPid;

	private static long _seenAtMs;

	private static int _missingLogged;

	internal static bool MayAsk(long explorerAgeMs, long standsForMs) => explorerAgeMs >= ExplorerAgeMs && standsForMs >= StandsForMs;

	internal static bool Ready
	{
		get
		{
			nint desktop = GetShellWindow();
			if (desktop == 0 || GetWindowThreadProcessId(desktop, out uint pid) == 0)
			{
				return false;
			}
			lock (ReadyGate)
			{
				if (_readyPid == pid)
				{
					return true;
				}
			}
			bool stands = IconList(desktop) != 0 && SendMessageTimeout(desktop, 0, 0, 0, 2u, 500u, out _) != 0;
			long age = 0L;
			try
			{
				using System.Diagnostics.Process explorer = System.Diagnostics.Process.GetProcessById((int)pid);
				age = (long)(DateTime.Now - explorer.StartTime).TotalMilliseconds;
			}
			catch
			{
				stands = false;
			}
			lock (ReadyGate)
			{
				long now = Environment.TickCount64;
				if (!stands || _seenPid != pid)
				{
					_seenPid = stands ? pid : 0u;
					_seenAtMs = now;
					return false;
				}
				if (!MayAsk(age, now - _seenAtMs))
				{
					return false;
				}
				_readyPid = pid;
				_missingLogged = 0;
				return true;
			}
		}
	}

	private static nint IconList(nint desktop)
	{
		nint view = FindWindowEx(desktop, 0, "SHELLDLL_DefView", null);
		for (nint worker = 0; view == 0 && (worker = FindWindowEx(0, worker, "WorkerW", null)) != 0;)
		{
			view = FindWindowEx(worker, 0, "SHELLDLL_DefView", null);
		}
		return view == 0 ? 0 : FindWindowEx(view, 0, "SysListView32", null);
	}

	// How many icons are there already. A plain question to the window, so it may be asked at any time; on a worker only.
	internal static int QuickCount()
	{
		nint desktop = GetShellWindow();
		nint list = desktop == 0 ? 0 : IconList(desktop);
		return list != 0 && SendMessageTimeout(list, 0x1004u, 0, 0, 2u, 300u, out nint count) != 0 ? (int)count : 0;
	}

	// On a worker only.
	internal static bool WaitReady(int ms)
	{
		long until = Environment.TickCount64 + ms;
		while (!Ready)
		{
			if (Environment.TickCount64 >= until)
			{
				return false;
			}
			Thread.Sleep(400);
		}
		return true;
	}

	[DllImport("user32.dll")]
	private static extern nint GetShellWindow();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint FindWindowEx(nint parent, nint after, string cls, string? title);

	[DllImport("user32.dll")]
	private static extern nint SendMessageTimeout(nint hwnd, uint msg, nint w, nint l, uint flags, uint ms, out nint result);

	private static IFolderView2? GetDesktopView()
	{
		if (!Ready)
		{
			return null;
		}
		Type t = Type.GetTypeFromCLSID(CLSID_ShellWindows);
		if ((object)t == null)
		{
			return null;
		}
		IShellWindows shellWindows = (IShellWindows)Activator.CreateInstance(t);
		if (shellWindows == null)
		{
			return null;
		}
		object loc = 0;
		object empty = 0;
		if (shellWindows.FindWindowSW(ref loc, ref empty, 8, out int _, 1, out object disp) != 0 || disp == null)
		{
			if (Interlocked.Exchange(ref _missingLogged, 1) == 0)
			{
				Logger.Log("Desktop: Explorer does not list its desktop in this session; icons are found by their names until Explorer starts again");
			}
			return null;
		}
		if (!(disp is IServiceProvider sp))
		{
			return null;
		}
		Guid sidBrowser = SID_STopLevelBrowser;
		Guid iidBrowser = IID_IShellBrowser;
		if (sp.QueryService(ref sidBrowser, ref iidBrowser, out object browserObj) != 0 || !(browserObj is IShellBrowser browser))
		{
			return null;
		}
		if (browser.QueryActiveShellView(out object shellView) != 0 || shellView == null)
		{
			return null;
		}
		return shellView as IFolderView2;
	}
}
