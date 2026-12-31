#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Win81Layer;

// How much of its red, green and blue a screen shows: 1, 1, 1 is the screen as it is.
internal readonly record struct Light(double R, double G, double B)
{
	internal static readonly Light Plain = new Light(1.0, 1.0, 1.0);

	internal Light Dimmed(double by) => new Light(R * by, G * by, B * by);

	internal Light Towards(Light to, double part) => new Light(R + (to.R - R) * part, G + (to.G - G) * part, B + (to.B - B) * part);

	internal double From(Light o) => Math.Max(Math.Abs(R - o.R), Math.Max(Math.Abs(G - o.G), Math.Abs(B - o.B)));

	// The light of a body this hot (Tanner Helland's fit of Mitchell Charity's table), with 6500 K as the screen's own white.
	internal static Light Of(double kelvin)
	{
		Light white = Raw(6500.0), l = Raw(Math.Clamp(kelvin, 1200.0, 6500.0));
		return new Light(Math.Min(1.0, l.R / white.R), Math.Min(1.0, l.G / white.G), Math.Min(1.0, l.B / white.B));
	}

	private static Light Raw(double kelvin)
	{
		double t = kelvin / 100.0;
		double g = 99.4708025861 * Math.Log(t) - 161.1195681661, b = t <= 19.0 ? 0.0 : 138.5177312231 * Math.Log(t - 10.0) - 305.0447927307;
		return new Light(1.0, Math.Clamp(g, 0.0, 255.0) / 255.0, Math.Clamp(b, 0.0, 255.0) / 255.0);
	}
}

// The curves of the screens (the card's gamma ramps): the one way to change the light of a screen that costs nothing while it
// lasts, does not show in pictures and recordings of the screen, and is gone when the curve is put back. The curve each
// screen had is kept, also in a file, so that it comes back whatever happens to the launcher.
internal static class ScreenLight
{
	internal interface IWorld
	{
		string[] Screens();

		ushort[]? Read(string screen);

		bool Write(string screen, ushort[] curve);

		string Kept { get; }
	}

	internal static IWorld World = new Real();

	private static readonly object Gate = new object();

	private static readonly Dictionary<string, ushort[]> Own = new Dictionary<string, ushort[]>(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<string, ushort[]> Shown = new Dictionary<string, ushort[]>(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<string, double> Dims = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

	private static Light _now = Light.Plain, _to = Light.Plain;

	private static double _step = 1.0;

	private static bool _going;

	// How much of what was asked for Windows took: below 1 where it does not allow curves that far from the plain one.
	internal static double Reach { get; private set; } = 1.0;

	internal static Light Now { get { lock (Gate) { return _now; } } }

	internal static Light To { get { lock (Gate) { return _to; } } }

	internal static double DimOf(string screen) { lock (Gate) { return Dims.GetValueOrDefault(screen, 1.0); } }

	internal static bool Changed { get { lock (Gate) { return Own.Count > 0; } } }

	// Smoothly there, in about this many ms; 0 at once. Any thread, returns at once.
	internal static void Go(Light to, int ms)
	{
		lock (Gate)
		{
			_to = to;
			double far = to.From(_now);
			_step = ms <= 0 ? 10.0 : Math.Max(0.004, far / Math.Max(1.0, ms / 30.0));
			if (_going || (far == 0.0 && Shown.Count == 0 && Dims.Count == 0))
			{
				return;
			}
			_going = true;
		}
		Task.Run(Walk);
	}

	// One screen darker, for those that take no orders about their own brightness. 1: as it is.
	internal static void Dim(string screen, double to)
	{
		lock (Gate)
		{
			to = Math.Clamp(to, 0.2, 1.0);
			if (to >= 1.0 ? !Dims.Remove(screen) : Dims.TryGetValue(screen, out double had) && had == to)
			{
				return;
			}
			if (to < 1.0)
			{
				Dims[screen] = to;
			}
			if (_going)
			{
				_again = true;
				return;
			}
			_going = true;
		}
		Task.Run(Walk);
	}

	private static bool _again;

	private static void Walk()
	{
		while (true)
		{
			Light at;
			bool last;
			lock (Gate)
			{
				double far = _to.From(_now);
				_now = far <= _step ? _to : _now.Towards(_to, _step / far);
				at = _now;
				last = at == _to;
				_again = false;
			}
			long began = Environment.TickCount64;
			try { Write(at); }
			catch (Exception ex) { Logger.Log("Screen light: " + ex.Message); }
			lock (Gate)
			{
				if (last && _to == at && !_again)
				{
					_going = false;
					return;
				}
			}
			Thread.Sleep((int)Math.Clamp(30 - (Environment.TickCount64 - began), 1, 30));
		}
	}

	private static readonly object Writing = new object();

	private static void Write(Light at)
	{
		lock (Writing)
		{
			foreach (string screen in World.Screens())
			{
				double dim = DimOf(screen);
				bool plain = at == Light.Plain && dim >= 1.0;
				ushort[]? own;
				lock (Gate)
				{
					if (!Own.TryGetValue(screen, out own) && plain)
					{
						continue;
					}
				}
				if (own == null)
				{
					own = World.Read(screen);
					if (own == null)
					{
						continue;   // no curves here (some remote and virtual screens)
					}
					if (!Sound(own))
					{
						own = Straight();
					}
					lock (Gate)
					{
						Own[screen] = own;
					}
					Keep();
				}
				if (plain)
				{
					World.Write(screen, own);
					lock (Gate)
					{
						Own.Remove(screen);
						Shown.Remove(screen);
					}
					Keep();
					continue;
				}
				Light want = at.Dimmed(dim);
				foreach (double part in Parts)
				{
					ushort[] curve = Curve(own, Light.Plain.Towards(want, part * Reach));
					if (World.Write(screen, curve))
					{
						if (part < 1.0)
						{
							Reach *= part;
							Logger.Log($"Screen light: Windows takes {Reach:P0} of this on {screen}");
						}
						lock (Gate)
						{
							Shown[screen] = curve;
						}
						break;
					}
				}
			}
		}
	}

	private static readonly double[] Parts = { 1.0, 0.85, 0.7, 0.55, 0.4 };

	internal static ushort[] Curve(ushort[] own, Light l)
	{
		ushort[] c = new ushort[768];
		for (int i = 0; i < 256; i++)
		{
			c[i] = (ushort)Math.Round(own[i] * l.R);
			c[256 + i] = (ushort)Math.Round(own[256 + i] * l.G);
			c[512 + i] = (ushort)Math.Round(own[512 + i] * l.B);
		}
		return c;
	}

	internal static ushort[] Straight()
	{
		ushort[] c = new ushort[768];
		for (int i = 0; i < 768; i++)
		{
			c[i] = (ushort)((i & 255) * 257);
		}
		return c;
	}

	// A curve someone made for this screen (a calibration), not one that another program left warm or black.
	private static bool Sound(ushort[] c) => c.Length == 768 && c[255] > 0xB000 && c[511] > 0xB000 && c[767] > 0xB000 && c[128] > 0x3000;

	// Windows gives the screens their plain curve back when a mode changes, after sleep and after some games: put ours on again
	// where it is not there. True: there was something to do.
	internal static bool Again()
	{
		string[] screens = World.Screens();
		bool lost = false;
		lock (Writing)
		{
			Light now;
			lock (Gate)
			{
				if (_going || (Own.Count == 0 && _to == Light.Plain && Dims.Count == 0))
				{
					return false;
				}
				now = _now;
			}
			foreach (string screen in screens)
			{
				ushort[]? shown;
				lock (Gate)
				{
					shown = Shown.GetValueOrDefault(screen);
				}
				if (shown == null && now == Light.Plain && DimOf(screen) >= 1.0)
				{
					continue;   // nothing is asked of this one
				}
				if (World.Read(screen) is ushort[] there && (shown == null || !Same(there, shown)))
				{
					lost = true;
				}
			}
			if (lost)
			{
				Write(now);
			}
		}
		return lost;
	}

	private static bool Same(ushort[] a, ushort[] b)
	{
		for (int i = 0; i < 768; i += 5)
		{
			if (Math.Abs(a[i] - b[i]) > 0x180)
			{
				return false;
			}
		}
		return true;
	}

	private static void Keep()
	{
		try
		{
			string text;
			lock (Gate)
			{
				text = string.Join('\n', Own.Select(o => o.Key + "|" + Convert.ToBase64String(MemoryMarshal.AsBytes(o.Value.AsSpan()))));
			}
			if (text.Length == 0)
			{
				File.Delete(World.Kept);
			}
			else
			{
				File.WriteAllText(World.Kept, text);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Screen light: " + ex.Message);
		}
	}

	// An earlier launcher left with the curves changed: what the screens had before comes from its file. on: the light is wanted
	// now as well, so they only become known; otherwise they are put back. True: there was something.
	internal static bool Recover(bool on)
	{
		try
		{
			if (!File.Exists(World.Kept))
			{
				return false;
			}
			foreach (string line in File.ReadAllLines(World.Kept))
			{
				int i = line.IndexOf('|');
				if (i <= 0)
				{
					continue;
				}
				ushort[] curve = MemoryMarshal.Cast<byte, ushort>(Convert.FromBase64String(line.Substring(i + 1))).ToArray();
				if (!Sound(curve))
				{
					continue;
				}
				if (on)
				{
					lock (Gate)
					{
						Own.TryAdd(line.Substring(0, i), curve);
					}
				}
				else
				{
					World.Write(line.Substring(0, i), curve);
				}
			}
			if (!on)
			{
				File.Delete(World.Kept);
				Logger.Log("Screen light: put back what an earlier launcher left");
			}
			return true;
		}
		catch (Exception ex)
		{
			Logger.Log("Screen light: " + ex.Message);
			return false;
		}
	}

	// The launcher ends: at once as they were.
	internal static void End()
	{
		lock (Gate)
		{
			_to = _now = Light.Plain;
			Dims.Clear();
		}
		try { Write(Light.Plain); }
		catch (Exception ex) { Logger.Log("Screen light: " + ex.Message); }
	}

	// Diagnostics.
	internal static void QaForget()
	{
		lock (Gate)
		{
			_to = _now = Light.Plain;
			Own.Clear();
			Shown.Clear();
			Dims.Clear();
			Reach = 1.0;
		}
	}

	internal static bool QaStill { get { lock (Gate) { return !_going; } } }

	internal sealed class Real : IWorld
	{
		public string Kept => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "screen-curves.txt");

		public string[] Screens() => System.Windows.Forms.Screen.AllScreens.Select(s => s.DeviceName).ToArray();

		public ushort[]? Read(string screen)
		{
			nint dc = CreateDC(null, screen, null, 0);
			if (dc == 0)
			{
				return null;
			}
			try
			{
				ushort[] c = new ushort[768];
				return GetDeviceGammaRamp(dc, c) ? c : null;
			}
			finally { DeleteDC(dc); }
		}

		public bool Write(string screen, ushort[] curve)
		{
			SettingsGuard.ThrowIfReadOnly("screen light " + screen);
			nint dc = CreateDC(null, screen, null, 0);
			if (dc == 0)
			{
				return false;
			}
			try { return SetDeviceGammaRamp(dc, curve); }
			finally { DeleteDC(dc); }
		}

		[DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateDC(string? driver, string device, string? output, nint mode);

		[DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);

		[DllImport("gdi32.dll")] private static extern bool GetDeviceGammaRamp(nint dc, [Out] ushort[] ramp);

		[DllImport("gdi32.dll")] private static extern bool SetDeviceGammaRamp(nint dc, [In] ushort[] ramp);
	}
}
