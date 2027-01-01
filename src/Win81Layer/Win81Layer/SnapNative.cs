#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Win81Layer;

// The bar of arrangements that Windows itself brings at the top of the screen ("Show snap layouts when I drag a window to the top
// of my screen" in its settings). While the launcher's own is on, that one is switched off: two bars for one drag are in each
// other's way, and which of them came first was a matter of milliseconds. What stood there before is noted first, in a small file of
// its own, because the supervisor and the uninstaller put it back too when the launcher cannot. Everything else Windows does with
// windows (Win and the arrows, a throw to the top, its choice at the maximize button) is left alone.
internal static class SnapNative
{
	private const string Name = "EnableSnapBar";

	internal static string Where = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced";

	internal static string? QaNote;   // a test works on a key and a note of its own

	private static readonly object Turn = new object();

	private static string Note => QaNote ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "snapbar.was");

	internal static bool Changed => File.Exists(Note);

	// Explorer does not bring its bar in this session: then ours has nobody to make room for.
	internal static volatile bool Silent;

	// ours: the launcher's own bar is on. True when something was changed.
	internal static bool Follow(bool ours)
	{
		if (QaNote == null && SettingsStore.ReadOnlyDiagnostics)
		{
			return false;
		}
		if (QaNote == null && !ours && GetSystemMetrics(0x2000) != 0)   // SM_SHUTTINGDOWN
		{
			return false;   // at the end of a session it stays off, whoever asks: Explorer reads it at the next sign-in before we are there
		}
		lock (Turn)
		{
			try
			{
				if (!ours && !File.Exists(Note))
				{
					return false;   // never changed by us
				}
				using RegistryKey? k = Registry.CurrentUser.OpenSubKey(Where, writable: true);
				if (k == null)
				{
					return false;
				}
				int? now = k.GetValue(Name) as int?;
				if (ours)
				{
					if (now == 0)
					{
						Silent = true;
						return false;   // off already: by us, or by the user, and then there is no note and it stays so
					}
					Directory.CreateDirectory(Path.GetDirectoryName(Note)!);
					File.WriteAllText(Note, now?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none");
					k.SetValue(Name, 0, RegistryValueKind.DWord);
				}
				else
				{
					Silent = false;
					string was = File.ReadAllText(Note).Trim();
					if (now == 0)   // (not 0: the user has switched it on again in the settings of Windows)
					{
						if (int.TryParse(was, out int value) && value != 0)
						{
							k.SetValue(Name, value, RegistryValueKind.DWord);
						}
						else
						{
							k.DeleteValue(Name, throwOnMissingValue: false);   // as Windows has it: on
						}
					}
					File.Delete(Note);
				}
				if (QaNote == null)
				{
					Logger.Log("Snap layouts: Windows' own bar at the top is " + (ours ? "off while ours is on" : "as it was"));
					Tell(ours);
				}
				return true;
			}
			catch (Exception ex)
			{
				Logger.Log("Snap layouts: Windows' own bar: " + ex.Message);
				return false;
			}
		}
	}

	// Explorer reads the value once, when it starts, and again only when it is asked to: the settings page of Windows asks it through this
	// object, and so do we. Seen in a clean Windows 11 with real drags: with the value alone its bar still came, and no message to the
	// windows changed that. Where a later Windows has no such object, the value counts from the next sign-in on.
	private const int SnapBarSetting = 12;

	private static void Tell(bool ours)
	{
		nint shell = GetShellWindow();
		if (shell == IntPtr.Zero || GetWindowThreadProcessId(shell, out uint pid) == 0)
		{
			return;   // no Explorer: it reads the value when it comes
		}
		// Its objects are not asked for while it is still coming up: Windows would start a stand-in for them, which takes Explorer's place.
		int young = 0;
		try
		{
			using Process explorer = Process.GetProcessById((int)pid);
			young = (int)Math.Clamp(Settled - (DateTime.Now - explorer.StartTime).TotalMilliseconds, 0, Settled);
		}
		catch (Exception)
		{
			young = ours ? Settled : 0;
		}
		if (!ours && young > 0)
		{
			return;
		}
		Task asked = Task.Run(async delegate
		{
			if (young > 0)
			{
				await Task.Delay(young).ConfigureAwait(false);
			}
			object? found = null, services = null;
			int said;
			try
			{
				Guid shellClass = new Guid("C2F03A33-21F5-47FA-B4BB-156362A2F239"), anyServices = typeof(IServices).GUID, service = new Guid("53660488-8855-460B-A9AB-5CFC6B5012CA"), kept = typeof(IKeptSettings).GUID;
				said = CoCreateInstance(in shellClass, IntPtr.Zero, 0x404, in anyServices, out services);
				if (said >= 0)
				{
					said = ((IServices)services!).QueryService(in service, in kept, out found);
				}
				if (said >= 0)
				{
					said = ((IKeptSettings)found!).ReadAgain(SnapBarSetting);
				}
			}
			catch (Exception ex)
			{
				said = ex.HResult;
			}
			finally
			{
				if (found != null) { Marshal.ReleaseComObject(found); }
				if (services != null) { Marshal.ReleaseComObject(services); }
			}
			Silent = ours && said >= 0;
			Logger.Log("Snap layouts: Windows' own bar: " + (said >= 0 ? "Explorer has read the setting again" : $"Explorer takes it at the next sign-in (0x{said:X8})"));
		});
		if (!ours)
		{
			asked.Wait(1500);   // (this process may end right after)
		}
	}

	private const int Settled = 30000;

	[ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IServices
	{
		[PreserveSig]
		int QueryService(in Guid service, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? found);
	}

	[ComImport, Guid("4214F6FA-EB36-4E2F-9CA2-23FDC1832DF7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IKeptSettings
	{
		[PreserveSig]
		int ReadAgain(int which);
	}

	[DllImport("ole32.dll")]
	private static extern int CoCreateInstance(in Guid what, nint outer, uint where, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? made);

	[DllImport("user32.dll")]
	private static extern int GetSystemMetrics(int what);

	[DllImport("user32.dll")]
	private static extern nint GetShellWindow();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
}
