using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Media;

namespace Win81Layer;

public static class AudioSessions
{
	private static readonly Guid CLSID_MMDeviceEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");

	private static readonly Guid IID_IAudioSessionManager2 = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");

	public static List<AudioSessionVm> Enumerate()
	{
		List<AudioSessionVm> list = new List<AudioSessionVm>();
		try
		{
			Type t = Type.GetTypeFromCLSID(CLSID_MMDeviceEnumerator);
			if ((object)t == null)
			{
				return list;
			}
			IMMDeviceEnumerator en = (IMMDeviceEnumerator)Activator.CreateInstance(t);
			if (en.GetDefaultAudioEndpoint(0, 1, out IMMDevice dev) != 0 || dev == null)
			{
				return list;
			}
			Guid iid = IID_IAudioSessionManager2;
			if (dev.Activate(ref iid, 1, IntPtr.Zero, out object o) != 0)
			{
				return list;
			}
			IAudioSessionManager2 mgr = (IAudioSessionManager2)o;
			if (mgr.GetSessionEnumerator(out IAudioSessionEnumerator sessions) != 0)
			{
				return list;
			}
			if (sessions.GetCount(out var count) != 0)
			{
				return list;
			}
			HashSet<int> seen = new HashSet<int>();
			for (int i = 0; i < count; i++)
			{
				if (sessions.GetSession(i, out IAudioSessionControl2 ctl) != 0 || ctl == null || (ctl.GetState(out var state) == 0 && state == 2))
				{
					continue;
				}
				bool isSystem = ctl.IsSystemSoundsSession() == 0;
				ctl.GetProcessId(out var pid);
				if ((isSystem || pid == 0 || seen.Add(pid)) && ctl is ISimpleAudioVolume vol)
				{
					vol.GetMasterVolume(out var level);
					vol.GetMute(out var mute);
					string name;
					ImageSource icon;
					if (!isSystem)
					{
						(name, icon) = Describe(pid);
					}
					else
					{
						name = "System sounds";
						icon = null;
					}
					list.Add(new AudioSessionVm(vol, name, icon, (int)Math.Round(level * 100f), mute));
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Audio sessions enumerate failed: " + ex.Message);
		}
		return list.OrderBy<AudioSessionVm, string>((AudioSessionVm s) => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
	}

	// The programs (full paths) that play or record sound at this moment, on any device.
	internal static HashSet<string> LoudPrograms()
	{
		HashSet<string> loud = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		try
		{
			Type t = Type.GetTypeFromCLSID(CLSID_MMDeviceEnumerator);
			if (t == null || ((IMMDeviceEnumerator)Activator.CreateInstance(t)).EnumAudioEndpoints(2, 1, out IMMDeviceCollection devices) != 0 || devices.GetCount(out int n) != 0)
			{
				return loud;
			}
			for (int d = 0; d < n; d++)
			{
				Guid iid = IID_IAudioSessionManager2;
				if (devices.Item(d, out IMMDevice dev) != 0 || dev.Activate(ref iid, 1, IntPtr.Zero, out object o) != 0
					|| ((IAudioSessionManager2)o).GetSessionEnumerator(out IAudioSessionEnumerator sessions) != 0 || sessions.GetCount(out int count) != 0)
				{
					continue;
				}
				for (int i = 0; i < count; i++)
				{
					if (sessions.GetSession(i, out IAudioSessionControl2 ctl) == 0 && ctl != null && ctl.GetState(out int state) == 0 && state == 1
						&& ctl.GetProcessId(out int pid) == 0 && pid > 4 && ProcessPaths.Ask((uint)pid) is string path)
					{
						loud.Add(path);
					}
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Programs with sound: " + ex.Message);
		}
		return loud;
	}

	// A session row's icon: the seasonal app icon at the row's 27 DIP while one applies, otherwise the program's own.
	internal static ImageSource IconFor(string processName, string file)
	{
		if (SeasonalAppIcons.KeyForProcess(processName, file) is string seasonalKey
			&& SeasonalAppIcons.Frame(seasonalKey, SeasonalAppIcons.Px(27.0)) is ImageSource art)
		{
			return art;
		}
		return file != null ? AppInventory.LoadIcon(file) : null;
	}

	private static (string, ImageSource?) Describe(int pid)
	{
		try
		{
			Process p = Process.GetProcessById(pid);
			string file = null;
			try
			{
				file = p.MainModule?.FileName;
			}
			catch
			{
			}
			string name = p.ProcessName;
			if (file != null)
			{
				try
				{
					string fd = FileVersionInfo.GetVersionInfo(file).FileDescription;
					if (!string.IsNullOrWhiteSpace(fd))
					{
						name = fd;
					}
				}
				catch
				{
				}
				return (name, IconFor(p.ProcessName, file));
			}
			return (name, IconFor(p.ProcessName, null));
		}
		catch
		{
			return ("App", null);
		}
	}
}
