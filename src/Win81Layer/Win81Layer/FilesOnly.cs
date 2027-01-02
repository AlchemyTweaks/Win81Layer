#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Win81Layer;

// "Only ours": while the launcher runs and folders open in its own windows, a folder, a drive, This PC or the bin that is opened
// from the desktop or from another program opens in them too. Windows asks a registered command (IExecuteCommand) which this
// running program answers, so nothing is started for it. All of it stands in the registry of this one user, under a name of its
// own; what was there before is noted and comes back when it is switched off, when the launcher ends, and with every way back to
// Windows' own shell. Windows' own "Open" stays in the menus as it is.
//
// Should the launcher be gone without having cleaned up, Windows starts this program with -Embedding: that one opens the folder
// in Windows' File Explorer, takes the names out of the registry and ends. It never starts a shell.
internal static class FilesOnly
{
	internal static readonly Guid Command = new Guid("6B1C1E0B-9A55-4C0E-8C55-3F5A3B8D7E21");

	internal const string Verb = "AlchemyFiles";

	private const string Notes = "Software\\Win81Layer\\FilesOnly";

	// (the programs' names for: a folder, a drive, This PC, the Recycle Bin, the user's own folder)
	private static readonly string[] Places =
	{
		"Directory", "Drive", "CLSID\\{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "CLSID\\{645FF040-5081-101B-9F08-00AA002F954E}", "CLSID\\{59031A47-3F72-44A7-89C5-5595FE6B30EE}"
	};

	private static readonly object Gate = new object();

	private static uint _cookie;

	private static bool _alive;

	private static Factory? _factory;   // (Windows holds it through its COM face only)

	internal static string? QaClasses;   // diagnostics: another place in the registry instead of the real one

	private static string Classes => QaClasses ?? "Software\\Classes";

	internal static bool Wanted(AppSettings s) => FileBrowser.Wanted(s) && s.FilesOnly;

	// The settings changed, or the launcher is up: what is registered follows. Off the UI thread; quick when nothing changed.
	internal static void Follow()
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		Picker.Follow();
		ThreadPool.QueueUserWorkItem(delegate
		{
			try
			{
				if (Wanted(SettingsStore.FastSnapshot) && ElevatedToo.Ready)
				{
					Serve();
					Write(OwnExe());
				}
				else
				{
					Remove();
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Files, only ours: " + ex.Message);
			}
		});
	}

	private static bool? _followed;

	// Upkeep of the shell: the first time some seconds after the start, then only when the answer has changed.
	internal static void Tick(bool safeMode)
	{
		bool want = !safeMode && Wanted(SettingsStore.FastSnapshot) && ElevatedToo.Ready;
		if (_followed != want)
		{
			_followed = want;
			if (!safeMode)
			{
				Follow();
			}
		}
	}

	private static string OwnExe() => Environment.ProcessPath ?? "";

	// ----- the registry

	internal static bool Registered
	{
		get
		{
			using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Classes + "\\" + Places[0] + "\\shell\\" + Verb);
			return key != null;
		}
	}

	internal static void Write(string exe)
	{
		if (exe.Length == 0)
		{
			return;
		}
		lock (Gate)
		{
			using RegistryKey classes = Registry.CurrentUser.CreateSubKey(Classes);
			using RegistryKey notes = Registry.CurrentUser.CreateSubKey(QaClasses == null ? Notes : QaClasses + "\\Notes");
			string id = Command.ToString("B").ToUpperInvariant();
			if (notes.GetValue("CLSID") == null)
			{
				using RegistryKey? had = classes.OpenSubKey("CLSID");
				notes.SetValue("CLSID", had != null ? "k" : "-");
			}
			// the program first: a command without one would only show an error
			using (RegistryKey server = classes.CreateSubKey("CLSID\\" + id + "\\LocalServer32"))
			{
				Set(server, "", "\"" + exe + "\"");
			}
			using (RegistryKey own = classes.CreateSubKey("CLSID\\" + id))
			{
				Set(own, "", Brand.Name + ", open a folder");
			}
			foreach (string place in Places)
			{
				if (notes.GetValue(place) == null)
				{
					// what was there: which keys, and whose command came first
					using RegistryKey? had = classes.OpenSubKey(place), shell = classes.OpenSubKey(place + "\\shell");
					string? first = shell?.GetValue("") as string;
					notes.SetValue(place, (had != null ? "k" : "-") + (shell != null ? "s" : "-") + (first != null && first != Verb ? "=" + first : ""));
				}
				using (RegistryKey verb = classes.CreateSubKey(place + "\\shell\\" + Verb))
				{
					Set(verb, "", "Open in " + Brand.Name);
					Set(verb, "Icon", "\"" + exe + "\",0");
					Set(verb, "MultiSelectModel", "Player");
				}
				using (RegistryKey command = classes.CreateSubKey(place + "\\shell\\" + Verb + "\\command"))
				{
					Set(command, "DelegateExecute", id);
				}
				using RegistryKey menu = classes.CreateSubKey(place + "\\shell");
				Set(menu, "", Verb);   // (last: only now is it the one that a double click takes)
			}
		}
	}

	private static void Set(RegistryKey key, string name, string value)
	{
		if (key.GetValue(name) as string != value)
		{
			key.SetValue(name, value);
		}
	}

	// Everything as it was. What another program has changed since is left to it.
	internal static void Remove()
	{
		lock (Gate)
		{
			Stop();
			using RegistryKey? notes = Registry.CurrentUser.OpenSubKey(QaClasses == null ? Notes : QaClasses + "\\Notes");
			using RegistryKey? classes = Registry.CurrentUser.OpenSubKey(Classes, writable: true);
			if (classes == null || notes == null && classes.OpenSubKey(Places[0] + "\\shell\\" + Verb) is null)
			{
				return;
			}
			foreach (string place in Places)
			{
				string was = notes?.GetValue(place) as string ?? "ks";
				using (RegistryKey? menu = classes.OpenSubKey(place + "\\shell", writable: true))
				{
					if (menu == null)
					{
						continue;
					}
					if (menu.GetValue("") as string == Verb)
					{
						if (was.Length > 3 && was[2] == '=')
						{
							menu.SetValue("", was.Substring(3));
						}
						else
						{
							menu.DeleteValue("", throwOnMissingValue: false);
						}
					}
					menu.DeleteSubKeyTree(Verb, throwOnMissingSubKey: false);
				}
				if (was.Length > 1 && was[1] == '-')
				{
					Drop(classes, place + "\\shell");
				}
				if (was.Length > 0 && was[0] == '-')
				{
					Drop(classes, place);
				}
			}
			classes.DeleteSubKeyTree("CLSID\\" + Command.ToString("B").ToUpperInvariant(), throwOnMissingSubKey: false);
			if (notes?.GetValue("CLSID") as string == "-")
			{
				Drop(classes, "CLSID");
			}
			Registry.CurrentUser.DeleteSubKeyTree(QaClasses == null ? Notes : QaClasses + "\\Notes", throwOnMissingSubKey: false);
			using RegistryKey? ours = Registry.CurrentUser.OpenSubKey("Software\\Win81Layer");
			if (ours is { SubKeyCount: 0, ValueCount: 0 })
			{
				Registry.CurrentUser.DeleteSubKey("Software\\Win81Layer", throwOnMissingSubKey: false);
			}
		}
	}

	// A key that we made goes again when nobody else has put anything into it.
	private static void Drop(RegistryKey classes, string path)
	{
		using (RegistryKey? key = classes.OpenSubKey(path))
		{
			if (key == null || key.SubKeyCount > 0 || key.ValueCount > 0)
			{
				return;
			}
		}
		classes.DeleteSubKey(path, throwOnMissingSubKey: false);
	}

	// ----- the answer to Windows

	private static void Serve()
	{
		lock (Gate)
		{
			if (_cookie != 0)
			{
				return;
			}
			if (!_alive)
			{
				_alive = CoIncrementMTAUsage(out _) >= 0;   // Windows' own threads bring the calls, never the one of the windows
			}
			_factory ??= new Factory();
			Guid id = Command;
			Marshal.ThrowExceptionForHR(CoRegisterClassObject(ref id, _factory, 4u, 1u, out _cookie));
		}
	}

	private static void Stop()
	{
		if (_cookie != 0)
		{
			CoRevokeClassObject(_cookie);
			_cookie = 0;
		}
	}

	// Started by Windows because nobody answered: opens in File Explorer what was asked for, and the names go.
	internal static int Stand()
	{
		using ManualResetEventSlim done = new ManualResetEventSlim();
		Thread serve = new Thread((ThreadStart)delegate
		{
			Native = done;
			Serve();
			OwnOutside.Serve();   // (or for the one that opens a text: Windows does not say which)
		});
		serve.SetApartmentState(ApartmentState.MTA);
		serve.Start();
		serve.Join();
		done.Wait(30000);
		Thread.Sleep(400);   // (the answer has to get back first)
		lock (Gate)
		{
			Stop();
		}
		OwnOutside.Stop();
		try
		{
			if (!Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName).Any(p => p.Id != Environment.ProcessId))
			{
				Remove();
				OwnOutside.Leave();
			}
		}
		catch
		{
		}
		return 0;
	}

	internal static ManualResetEventSlim? Native;

	// other: what it does with the files instead (OwnOutside); null: it opens folders.
	[ComVisible(true)]
	internal sealed class Factory : IClassFactory
	{
		private readonly Action<List<string>>? _other;

		internal Factory(Action<List<string>>? other = null) => _other = other;

		public int CreateInstance(IntPtr outer, ref Guid iid, out IntPtr made)
		{
			made = IntPtr.Zero;
			if (outer != IntPtr.Zero)
			{
				return unchecked((int)0x80040110);
			}
			IntPtr one = Marshal.GetIUnknownForObject(new OpenIt(_other));
			int hr = Marshal.QueryInterface(one, in iid, out made);
			Marshal.Release(one);
			return hr;
		}

		public int LockServer(bool hold) => 0;
	}

	// One opening. Windows tells it what is chosen and where it was chosen, then says: now.
	[ComVisible(true)]
	private sealed class OpenIt : IExecuteCommand, IObjectWithSelection, IInitializeCommand, IObjectWithSite
	{
		private readonly Action<List<string>>? _other;

		private IShellItemArray? _what;

		internal OpenIt(Action<List<string>>? other) => _other = other;

		public int SetKeyState(uint state) => 0;

		public int SetParameters(string? parameters) => 0;

		public int SetPosition(long at) => 0;

		public int SetShowWindow(int show) => 0;

		public int SetNoShowUI(bool quiet) => 0;

		public int SetDirectory(string? directory) => 0;

		public int SetSelection(IShellItemArray? what)
		{
			_what = what;
			return 0;
		}

		public int GetSelection(ref Guid iid, out IntPtr what)
		{
			what = IntPtr.Zero;
			return unchecked((int)0x80004001);
		}

		public int Initialize(string? name, IntPtr bag) => 0;

		public int SetSite(object? site) => 0;

		public int GetSite(ref Guid iid, out IntPtr site)
		{
			site = IntPtr.Zero;
			return unchecked((int)0x80004005);
		}

		public int Execute()
		{
			long t0 = Stopwatch.GetTimestamp();
			try
			{
				List<string> places = new List<string>();
				uint count = 0;
				_what?.GetCount(out count);
				for (uint i = 0; i < (_other == null ? Math.Min(count, 20u) : count); i++)   // (20: windows of folders)
				{
					_what!.GetItemAt(i, out IShellItem item);
					places.Add(NameOf(item));
				}
				if (_other != null)
				{
					_other(places);
					return 0;
				}
				if (Native != null)
				{
					OpenNative(places);
					Native.Set();
					return 0;
				}
				byte[]? list = places.Count == 1 ? ListOf(_what!) : null;
				if (list != null && InPlace(places[0], list))
				{
					return 0;
				}
				foreach (string place in places)
				{
					Open(place, Path.IsPathRooted(place) ? list : null);
				}
				Logger.Log($"Files: {places.Count} opened from outside, answered in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.0} ms");
				return 0;
			}
			catch (Exception ex)
			{
				Logger.Log("Files, from outside: " + ex.Message);
				return unchecked((int)0x80004005);
			}
			finally
			{
				_what = null;
			}
		}
	}

	private static void Open(string place, byte[]? list)
	{
		if (!FileBrowser.TryShowNamed(place, list == null ? null : window => FilesShown.Stand(list, place, window)))
		{
			OpenNative(new[] { place });
		}
	}

	// Chosen inside a window of Windows' File Explorer (opened on purpose): it goes there itself, as it always did. After the
	// answer, as that window waits for it.
	private static bool InPlace(string place, byte[] list)
	{
		IntPtr front = GetForegroundWindow();
		StringBuilder name = new StringBuilder(64);
		GetClassName(front, name, 64);
		if (name.ToString() != "CabinetWClass")
		{
			return false;
		}
		// (an STA of its own: from any other thread Windows does not say which window it is)
		Thread ask = new Thread(() =>
		{
			bool went = false;
			string why = "";
			IntPtr what = Marshal.AllocCoTaskMem(list.Length);
			try
			{
				Marshal.Copy(list, 0, what, list.Length);
				went = FilesShown.GoOn(front, what, out why);
			}
			catch (Exception ex)
			{
				why = ex.Message;
			}
			finally
			{
				Marshal.FreeCoTaskMem(what);
			}
			Logger.Log("Files: in a window of Windows, " + (went ? "goes on there: " : "opens here: ") + why);
			if (!went)
			{
				Open(place, list);
			}
		}) { IsBackground = true, Name = "Files in place" };
		ask.SetApartmentState(ApartmentState.STA);
		ask.Start();
		return true;
	}

	// Windows' own name of the first one, as bytes.
	private static byte[]? ListOf(IShellItemArray what)
	{
		what.GetItemAt(0, out IShellItem item);
		if (SHGetIDListFromObject(item, out IntPtr list) < 0)
		{
			return null;
		}
		byte[]? b = FilesShown.Bytes(list);
		Marshal.FreeCoTaskMem(list);
		return b;
	}

	// The path of a folder, or Windows' name of a place that has none.
	private static string NameOf(IShellItem item)
	{
		foreach (uint kind in new[] { 0x80058000u, 0x80028000u })   // SIGDN_FILESYSPATH, SIGDN_DESKTOPABSOLUTEPARSING
		{
			if (item.GetDisplayName(kind, out IntPtr p) >= 0 && p != IntPtr.Zero)
			{
				string s = Marshal.PtrToStringUni(p) ?? "";
				Marshal.FreeCoTaskMem(p);
				if (s.Length > 0)
				{
					return s;
				}
			}
		}
		return "";
	}

	private static void OpenNative(IEnumerable<string> places)
	{
		foreach (string place in places.Where(p => p.Length > 0))
		{
			using Process? p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), place.StartsWith("::", StringComparison.Ordinal) ? "shell:" + place : "\"" + place + "\"") { UseShellExecute = false });
		}
	}

	// ----- Windows' faces

	[DllImport("ole32.dll")]
	internal static extern int CoRegisterClassObject(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] object factory, uint context, uint flags, out uint cookie);

	[DllImport("ole32.dll")]
	internal static extern int CoRevokeClassObject(uint cookie);

	[DllImport("ole32.dll")]
	internal static extern int CoIncrementMTAUsage(out IntPtr cookie);

	[DllImport("shell32.dll")]
	private static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object item, out IntPtr list);

	[DllImport("user32.dll")]
	private static extern IntPtr GetForegroundWindow();

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassName(IntPtr h, StringBuilder name, int room);

	[ComImport, Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	internal interface IClassFactory
	{
		[PreserveSig] int CreateInstance(IntPtr outer, ref Guid iid, out IntPtr made);

		[PreserveSig] int LockServer([MarshalAs(UnmanagedType.Bool)] bool hold);
	}

	[ComImport, Guid("7F9185B0-CB92-43C5-80A9-92277A4F7B54"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IExecuteCommand
	{
		[PreserveSig] int SetKeyState(uint state);

		[PreserveSig] int SetParameters([MarshalAs(UnmanagedType.LPWStr)] string? parameters);

		[PreserveSig] int SetPosition(long at);   // (a POINT, handed over as its eight bytes)

		[PreserveSig] int SetShowWindow(int show);

		[PreserveSig] int SetNoShowUI([MarshalAs(UnmanagedType.Bool)] bool quiet);

		[PreserveSig] int SetDirectory([MarshalAs(UnmanagedType.LPWStr)] string? directory);

		[PreserveSig] int Execute();
	}

	[ComImport, Guid("1C9CD5BB-98E9-4491-A60F-31AACC72B83C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IObjectWithSelection
	{
		[PreserveSig] int SetSelection(IShellItemArray? what);

		[PreserveSig] int GetSelection(ref Guid iid, out IntPtr what);
	}

	[ComImport, Guid("85075ACF-231F-40EA-9610-D26B7B58F638"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IInitializeCommand
	{
		[PreserveSig] int Initialize([MarshalAs(UnmanagedType.LPWStr)] string? name, IntPtr bag);
	}

	[ComImport, Guid("FC4801A3-2BA9-11CF-A229-00AA003D7352"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IObjectWithSite
	{
		[PreserveSig] int SetSite([MarshalAs(UnmanagedType.IUnknown)] object? site);

		[PreserveSig] int GetSite(ref Guid iid, out IntPtr site);
	}

	[ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellItem
	{
		[PreserveSig] int BindToHandler(IntPtr bind, ref Guid handler, ref Guid iid, out IntPtr made);

		[PreserveSig] int GetParent(out IShellItem parent);

		[PreserveSig] int GetDisplayName(uint kind, out IntPtr name);
	}

	[ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellItemArray
	{
		[PreserveSig] int BindToHandler(IntPtr bind, ref Guid handler, ref Guid iid, out IntPtr made);

		[PreserveSig] int GetPropertyStore(int flags, ref Guid iid, out IntPtr made);

		[PreserveSig] int GetPropertyDescriptionList(IntPtr type, ref Guid iid, out IntPtr made);

		[PreserveSig] int GetAttributes(int how, uint mask, out uint found);

		[PreserveSig] int GetCount(out uint count);

		[PreserveSig] int GetItemAt(uint i, out IShellItem item);
	}
}
