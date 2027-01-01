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

	private double _round;

	// UI thread. at: the panel on the screen, in device pixels; k: device pixels in a DIP; round: its corners, in DIP.
	internal void Show(nint panel, Rectangle at, double k, double round)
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
			_round = round;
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

	// The panel was put above all windows or back among them: its shadow goes along, right behind it.
	internal void Follow(nint panel)
	{
		if (_window != 0 && panel != 0)
		{
			SetWindowPos(_window, (GetWindowLong(panel, -20) & 0x00000008) != 0 ? -1 : -2, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
			SetWindowPos(_window, panel, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
		}
	}

	internal nint QaWindow => _window;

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

	private static (double Wide, double Down, double Strength) Now => MacTokens.Now is { New: true } t ? (t.ShadowPanel.Sigma, t.ShadowPanel.Down, t.ShadowPanel.Strength) : (14.0, 12.0, 0.46);

	// A shadow this soft is the same as that of a sharp-cornered box, and that one is a row times a column.
	private unsafe void Draw(double k)
	{
		long start = System.Diagnostics.Stopwatch.GetTimestamp();
		(double wide, double lower, double strength) = Now;
		(int side, int down) = ((int)Math.Round(2.58 * wide * k), (int)Math.Round(lower * k));
		int w = _at.Width + 2 * side, h = _at.Height + 2 * side;
		float[] across = Edge(w, side, _at.Width, wide * k), along = Edge(h, side, _at.Height, wide * k);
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
			Fill((uint*)bits, w, h, side, down, _at.Width, _at.Height, (float)(_round * k), across, along, (float)strength, MacTokens.Now.New && _round > 0.0 ? Outline.CornerOf(_round * k, 2.0, _at.Width, _at.Height) : null);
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

	private static unsafe void Fill(uint* p, int w, int h, int side, int down, int wide, int tall, float r, float[] across, float[] along, float strength = 0.46f, Outline.Corner? bent = null)
	{
		// What the panel itself covers stays empty, round corners included: a shadow that comes to lie over its panel must not show on it.
		int round = bent?.Size ?? (int)Math.Ceiling(r) + 1, x0 = side + 1, x1 = side + wide - 1, y0 = side - down, y1 = side + tall - down;
		float midX = side + wide * 0.5f, midY = side - down + tall * 0.5f, flatX = wide * 0.5f - r, flatY = tall * 0.5f - r;
		for (int y = 0; y < h; y++, p += w)
		{
			float row = along[y] * strength * 255.0f;
			bool under = y > y0 && y < y1;
			int cut = under && (y - y0 < round || y1 - y <= round) ? round : 0;
			for (int x = 0; x < w; x++)
			{
				if (under && x == x0 + cut)
				{
					x = Math.Max(x, x1 - cut);
				}
				float much = row * across[x];
				if (cut > 0 && x >= side && x < side + wide)
				{
					// (how far this pixel is outside the panel's edge; the first one inside still has its shadow under it)
					float qx = Math.Abs(x + 0.5f - midX) - flatX, qy = Math.Abs(y + 0.5f - midY) - flatY;
					int cx = Math.Min(x - side, side + wide - 1 - x), cy = Math.Min(y - side + down, side - down + tall - 1 - y);
					float away = bent != null ? cx >= 0 && cy >= 0 && cx < bent.Size && cy < bent.Size ? -bent.Away[cy * bent.Size + cx] : -Math.Min(cx, cy) - 0.5f : MathF.Sqrt(MathF.Max(qx, 0f) * MathF.Max(qx, 0f) + MathF.Max(qy, 0f) * MathF.Max(qy, 0f)) + MathF.Min(MathF.Max(qx, qy), 0f) - r;
					much *= Math.Clamp(away + 1.5f, 0f, 1f);
				}
				p[x] = (uint)(much + 0.5f) << 24;
			}
		}
	}

	// The shadow as a picture, and where it lies beside the panel's corner, in pixels.
	internal static unsafe (System.Windows.Media.Imaging.BitmapSource Picture, double X, double Y) QaPicture(Rectangle at, double k, double round)
	{
		(double wide, double lower, double strength) = Now;
		(int side, int down) = ((int)Math.Round(2.58 * wide * k), (int)Math.Round(lower * k));
		int w = at.Width + 2 * side, h = at.Height + 2 * side;
		uint[] px = new uint[w * h];
		fixed (uint* p = px)
		{
			Fill(p, w, h, side, down, at.Width, at.Height, (float)(round * k), Edge(w, side, at.Width, wide * k), Edge(h, side, at.Height, wide * k), (float)strength, MacTokens.Now.New ? Outline.CornerOf(round * k, 2.0, at.Width, at.Height) : null);
		}
		return (System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96.0, 96.0, System.Windows.Media.PixelFormats.Pbgra32, null, px, w * 4), -side, down - side);
	}

	// ----- QA: nothing of the shadow lies on its panel, corners included; it is there outside them; and it stays right behind a panel
	// that is put above all windows and back.
	internal static unsafe (bool Ok, string Note) QaCheck()
	{
		const int side = 36, down = 12, wide = 420, tall = 300;
		int w = wide + 2 * side, h = tall + 2 * side, on = 0, off = 0;
		foreach (float r in new[] { 0f, 8f, 14f, 22f, 33f })
		{
			uint[] made = new uint[w * h];
			fixed (uint* p = made)
			{
				Fill(p, w, h, side, down, wide, tall, r, Edge(w, side, wide, 14.0), Edge(h, side, tall, 14.0));
			}
			for (int y = 0; y < tall; y++)
			{
				for (int x = 0; x < wide; x++)
				{
					double qx = Math.Max(0.0, Math.Abs(x + 0.5 - wide / 2.0) - wide / 2.0 + r), qy = Math.Max(0.0, Math.Abs(y + 0.5 - tall / 2.0) - tall / 2.0 + r);
					double away = r == 0f ? -Math.Min(Math.Min(x, wide - 1 - x), Math.Min(y, tall - 1 - y)) - 0.5 : Math.Sqrt(qx * qx + qy * qy) - r;
					uint much = made[(y + side - down) * w + x + side] >> 24;
					on += qx > 0.0 && qy > 0.0 && away < -1.6 && much > 0 ? 1 : 0;      // inside a round corner
					on += (qx == 0.0 || qy == 0.0) && x > 1 && x < wide - 2 && y > 1 && y < tall - 2 && much > 0 ? 1 : 0;
					off += away > 1.0 && y > tall / 2 && much == 0 ? 1 : 0;              // outside the lower ones
				}
			}
		}
		(nint panel, bool was) = (CreateWindowEx(0x08000000 | 0x80 | 0x8, "Static", "", 0x80000000u, -6000, -6000, 200, 160, 0, 0, 0, 0), Qa);
		PanelShadow s = new PanelShadow();
		string order = "";
		try
		{
			Qa = true;
			SetWindowPos(panel, 0, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0040);
			s.Show(panel, new Rectangle(-6000, -6000, 200, 160), 1.0, 14.0);
			foreach (int band in new[] { -1, -2, -1, -2 })
			{
				SetWindowPos(panel, band, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
				s.Follow(panel);
				order += GetWindow(panel, 2) == s._window && (GetWindowLong(s._window, -20) & 0x8) == (GetWindowLong(panel, -20) & 0x8) ? "+" : "-";
			}
		}
		finally
		{
			s.End();
			Qa = was;
			DestroyWindow(panel);
		}
		return (on == 0 && off == 0 && order == "++++", $"{on} pixels of it on the panel, {off} missing outside its corners, right behind it {order}");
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
	[DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint which);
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
