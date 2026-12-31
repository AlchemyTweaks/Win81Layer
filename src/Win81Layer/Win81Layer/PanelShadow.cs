#nullable enable

using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Win81Layer;

// The soft shadow of a panel that floats: a window of its own right behind the panel, drawn once and laid over the screen by the
// compositor. The mouse goes through it, the panel does not get bigger for it, and it is gone when the panel is.
internal sealed class PanelShadow
{
	// The tests, which show no shadows otherwise.
	internal static bool Qa;

	internal static bool On => Qa || Look.Premium && !SettingsStore.ReadOnlyDiagnostics && SettingsStore.FastSnapshot.DeskCompShadows && !System.Windows.SystemParameters.HighContrast && !System.Windows.SystemParameters.IsRemoteSession;

	private const int Steps = 6, Later = 4;

	internal static int QaUp { get; private set; }

	internal static Rectangle QaAt { get; private set; }

	private nint _window;

	private Rectangle _at;

	private int _step;

	private bool _going;

	private DispatcherTimer? _timer;

	internal bool Shown => _window != 0 && !_going;

	// UI thread. at: the panel on the screen, in device pixels; k: device pixels in a DIP.
	internal void Show(nint panel, Rectangle at, double k)
	{
		if (!On || panel == 0 || at.Width < 16 || at.Height < 16 || (Shown && at == _at))
		{
			return;
		}
		try
		{
			bool fresh = _window == 0;
			if (fresh)
			{
				// layered, through to the mouse, never active, not in any list of windows; above the others like its panel
				int more = 0x00080000 | 0x00000020 | 0x08000000 | 0x00000080 | (GetWindowLong(panel, -20) & 0x00000008);
				_window = CreateWindowEx(more, "Static", "", 0x80000000u, at.X, at.Y, 1, 1, 0, 0, 0, 0);
				if (_window == 0)
				{
					return;
				}
				_step = Bloom.On ? -Later : 0;   // (once the panel has nearly its size)
				QaUp++;
			}
			_at = QaAt = at;
			_going = false;
			Draw(k);
			SetWindowPos(_window, panel, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040);   // right behind the panel, shown, not active
			Run();
		}
		catch (Exception ex)
		{
			Logger.Log("Panel shadow: " + ex.Message);
			End();
		}
	}

	internal void Hide()
	{
		if (_window != 0 && !_going)
		{
			_going = true;
			Run();
		}
	}

	private void Run()
	{
		if (!Motion.Enabled)
		{
			_step = _going ? 0 : Steps;
			Turn();
			return;
		}
		if (_timer == null)
		{
			_timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(14.0) };
			_timer.Tick += delegate
			{
				_step += _going ? -2 : 1;
				Turn();
			};
		}
		_timer.Start();
	}

	private void Turn()
	{
		_step = Math.Clamp(_step, -Later, Steps);
		if (_going && _step <= 0)
		{
			End();
			return;
		}
		Blend b = new Blend { Alpha = (byte)(255 * Math.Max(0, _step) / Steps), Format = 1 };
		UpdateLayeredWindow(_window, 0, 0, 0, 0, 0, 0, ref b, 2);
		if (!_going && _step == Steps)
		{
			_timer?.Stop();
		}
	}

	private void End()
	{
		_timer?.Stop();
		_timer = null;
		_going = false;
		if (_window != 0)
		{
			DestroyWindow(_window);
			_window = 0;
			QaUp--;
		}
	}

	internal static double LastMs { get; private set; }

	// A shadow this soft is the same as that of a sharp-cornered box, and that one is a row times a column.
	private unsafe void Draw(double k)
	{
		long start = System.Diagnostics.Stopwatch.GetTimestamp();
		(int side, int down) = ((int)Math.Round(36.0 * k), (int)Math.Round(12.0 * k));
		int w = _at.Width + 2 * side, h = _at.Height + 2 * side;
		float[] across = Edge(w, side, _at.Width, 14.0 * k), along = Edge(h, side, _at.Height, 14.0 * k);
		nint screen = GetDC(0), mem = CreateCompatibleDC(screen), dib = 0, old = 0;
		try
		{
			Header head = new Header { Size = 40, Width = w, Height = -h, Planes = 1, Bits = 32 };
			dib = CreateDIBSection(screen, ref head, 0, out nint bits, 0, 0);
			if (dib == 0)
			{
				return;
			}
			old = SelectObject(mem, dib);
			uint* p = (uint*)bits;
			// what the panel itself covers stays empty, all but its corners
			int round = (int)Math.Ceiling(17.0 * k), x0 = side + 1, x1 = side + _at.Width - 1, y0 = side - down, y1 = side + _at.Height - down;
			for (int y = 0; y < h; y++, p += w)
			{
				float row = along[y] * 0.46f * 255.0f;
				bool under = y > y0 && y < y1;
				int cut = under && (y - y0 < round || y1 - y <= round) ? round : 0;
				for (int x = 0; x < w; x++)
				{
					if (under && x == x0 + cut)
					{
						x = Math.Max(x, x1 - cut);
					}
					p[x] = (uint)(row * across[x] + 0.5f) << 24;
				}
			}
			GdiFlush();
			Point to = new Point(_at.X - side, _at.Y - side + down), from = default;
			Size size = new Size(w, h);
			Blend b = new Blend { Alpha = (byte)(255 * Math.Max(0, _step) / Steps), Format = 1 };
			UpdateLayeredWindow(_window, screen, ref to, ref size, mem, ref from, 0, ref b, 2);
		}
		finally
		{
			if (old != 0) SelectObject(mem, old);
			if (dib != 0) DeleteObject(dib);
			if (mem != 0) DeleteDC(mem);
			ReleaseDC(0, screen);
			LastMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
		}
	}

	// How much of a box from `from`, `length` long, reaches each place once it is blurred this wide.
	private static float[] Edge(int count, int from, int length, double wide)
	{
		float[] e = new float[count];
		for (int i = 0; i < count; i++)
		{
			e[i] = (float)(Rise((i + 0.5 - from) / wide) - Rise((i + 0.5 - from - length) / wide));
		}
		return e;

		static double Rise(double z)   // the normal distribution, to three places
		{
			double t = 1.0 / (1.0 + 0.2316419 * Math.Abs(z)), d = 0.3989423 * Math.Exp(-z * z / 2.0);
			double tail = d * t * (0.3193815 + t * (-0.3565638 + t * (1.781478 + t * (-1.821256 + t * 1.330274))));
			return z > 0.0 ? 1.0 - tail : tail;
		}
	}

	[StructLayout(LayoutKind.Sequential, Pack = 1)]
	private struct Blend
	{
		public byte Op, Flags, Alpha, Format;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Header
	{
		public int Size, Width, Height;
		public short Planes, Bits;
		public int Compression, Image, Across, Down, Used, Important;
	}

	[DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(int more, string kind, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint module, nint data);
	[DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
	[DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int which);
	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
	[DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(nint window, nint to, ref Point at, ref Size size, nint from, ref Point source, uint key, ref Blend blend, uint flags);
	[DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(nint window, nint to, nint at, nint size, nint from, nint source, uint key, ref Blend blend, uint flags);
	[DllImport("user32.dll")] private static extern nint GetDC(nint window);
	[DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
	[DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
	[DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
	[DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint thing);
	[DllImport("gdi32.dll")] private static extern bool DeleteObject(nint thing);
	[DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref Header head, uint usage, out nint bits, nint section, uint offset);
	[DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
