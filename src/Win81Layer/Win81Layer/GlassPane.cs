#nullable enable

using System;
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// The glass of the macOS style since 27 (specification 2.5), still a picture that is made once. What GlassBack does for the other
// styles ends with a small soft picture that is stretched over the panel; here the panel gets one of its own size, because its
// edge is part of the glass: the last ten pixels show the sharp picture bent inwards, and just inside the edge the pane is a
// little darker. The layers, from the back to the front: the copy, made small and soft; stronger colours; the brightness drawn
// towards the body, so that neither a white window nor a black desktop takes the pane over; a little of the body's own colour
// and of light; the floor under which no letter falls; the lens, the band, the grain. The rim is drawn by lines (Edge).
internal sealed class GlassPane
{
	// The place it was made for, in pixels of the screen.
	internal int W { get; private init; }

	internal int H { get; private init; }

	internal readonly MacGlass Glass;

	internal readonly bool Dark;

	// Blurred and dressed: blue, green, red and nothing, of 255.
	private readonly float[] _soft;

	private readonly int _sw, _sh;

	// What the lens shows, when it is kept (only under a bar, whose islands get wider and narrower while it is there).
	private readonly byte[]? _sharp;

	private readonly int _shw, _shh;

	private readonly Dressing _dress;

	internal readonly record struct Spot(int X, int Y, int W, int H, double Round, double Scale);

	internal sealed record Piece(BitmapSource Picture, Spot For);

	// The first picture, cut while the copy of the screen was there.
	internal Piece? First;

	internal Piece? PieceOf(Rectangle at, double round, double scale, bool edge) => at.Width < 2 || at.Height < 2 ? null : new Piece(Cut(at.X, at.Y, at.Width, at.Height, round, scale, edge), new Spot(at.X, at.Y, at.Width, at.Height, round, scale));

	// What one pixel goes through.
	internal readonly struct Dressing
	{
		private readonly float _b, _g, _r, _y, _colour, _light, _tint, _veil, _under;

		internal readonly bool Dark;

		// Holds the pane on its side of the light its letters need, and levels off towards it: for a dark one how much is left of a pixel, by
		// the root of its light; for a light one how far it goes to white, by its brightness.
		private readonly float[] _hold;

		// A row of the pane: a little light falls on it from above, and everything that is laid over each pixel alike is one step.
		internal readonly record struct Row(Vector128<float> Add, float Keep, float Low);

		internal Dressing(Color body, MacGlass g, Color ink, double read, bool rest, double under)
		{
			(_b, _g, _r) = (body.B, body.G, body.R);
			_y = 0.2126f * _r + 0.7152f * _g + 0.0722f * _b;
			Dark = GlassBack.Light(body.R, body.G, body.B) < 0.3;
			(_colour, _light, _tint, _veil) = ((float)g.Saturation, (float)g.Light, (float)g.Tint, Dark && !rest ? (float)g.Veil : 0f);   // (dark rest is black on purpose)
			double of = GlassBack.Light(ink.R, ink.G, ink.B) + 0.05;
			_hold = Hold(Dark, (float)(Dark ? 0.985 * of / read - 0.05 : Math.Min(0.94, 1.015 * of * read - 0.05)));   // (a hair more than asked for: what follows is rounded)
			_under = Dark ? (float)(1.0 - under) : 1f;
		}

		private static (bool, float) _heldFor;

		private static float[]? _held;

		private static float[] Hold(bool dark, float limit)
		{
			if (_held is float[] last && _heldFor == (dark, limit))
			{
				return last;
			}
			float[] t = new float[1025];
			for (int i = 0; i < t.Length; i++)
			{
				double v = i / 1024.0;
				if (dark)
				{
					double l = v * v, knee = limit * 0.5;
					t[i] = l <= knee ? 1f : (float)(GlassBack.Seen(knee + (limit - knee) * (1.0 - Math.Exp(-(l - knee) / (limit - knee)))) / GlassBack.Seen(l));
					continue;
				}
				// (letters are read by the light of a grey as bright as the pixel: a colour has more, never less)
				double has = GlassBack.Light(v * 255.0, v * 255.0, v * 255.0), room = (1.0 - limit) * 0.45, from = limit + room;
				t[i] = has >= from || v >= 1.0 ? 0f : (float)((GlassBack.Seen(from - room * (1.0 - Math.Exp(-(from - has) / room))) - v) / (1.0 - v));
			}
			(_held, _heldFor) = (t, (dark, limit));
			return t;
		}

		// up: how much of the light from above falls on this row. (free, in Do: the share of its light a dark pane does not hold back, at the
		// very edge, where no letter stands: else a dark lens shows nothing of what it bends.)
		internal Row At(float up)
		{
			float a = (1f - _tint) * (1f - _veil), shine = 0.055f * up;
			Vector128<float> own = Vector128.Create(_b, _g, _r, 0f) * (_tint * (1f - _veil)) + Vector128.Create(249f, 252f, 255f, 0f) * _veil;
			return new Row(own * (1f - shine) + Vector128.Create(255f * shine), a * (1f - shine), 0.11f * (1f - up));
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal Vector128<float> Do(Vector128<float> c, in Row row, float[] light, float free = 0f)
		{
			c *= _under;
			float y = Vector128.Dot(c, Vector128.Create(0.0722f, 0.7152f, 0.2126f, 0f));
			Vector128<float> grey = Vector128.Create(y), all = Vector128.Create(255f);
			// (Native: nothing here is ever not a number or beyond an int, and the careful forms cost the edge a sixth more time for the same picture)
			c = Vector128.MinNative(Vector128.MaxNative(grey + (c - grey) * _colour, Vector128<float>.Zero), all);
			// towards the body's brightness: darker by a share of the colour, so a red stays that red; lighter by white
			float to = y + (_y - y) * _light;
			c = to <= y ? c * (to / (y > 1f ? y : 1f)) : c + (all - c) * ((to - y) / (255f - y));
			c = c * row.Keep + row.Add;
			if (Dark)
			{
				Vector128<int> i = Vector128.ConvertToInt32Native(c * 16f);
				float l = 0.0722f * light[i.GetElement(0)] + 0.7152f * light[i.GetElement(1)] + 0.2126f * light[i.GetElement(2)];
				float hold = _hold[float.ConvertToIntegerNative<int>(MathF.Sqrt(l) * 1024f)];
				hold += (1f - hold) * free;
				return c * (hold * (1f - row.Low * (1f - hold)));   // (what is held back is so a little more at the foot: the pane has a top and a foot over a white window too)
			}
			return c + (all - c) * _hold[float.ConvertToIntegerNative<int>(Vector128.Dot(c, Vector128.Create(0.0722f, 0.7152f, 0.2126f, 0f)) * (1024f / 255.01f))];
		}
	}

	internal GlassPane(GlassBack.Small raw, int w, int h, MacGlass g, Color body, Color ink, bool rest, byte[]? sharp = null, int sharpWide = 0, int sharpTall = 0)
	{
		(W, H, Glass, _sw, _sh, _sharp, _shw, _shh) = (w, h, g, raw.W, raw.H, sharp, sharpWide, sharpTall);
		double under = 0.0;
		if (g.Under > 0.0)
		{
			double mean = 0.0;
			for (int i = 0; i < raw.C.Length; i += 3)
			{
				mean += 0.2126 * raw.C[i] + 0.7152 * raw.C[i + 1] + 0.0722 * raw.C[i + 2];
			}
			under = g.Under * Math.Clamp((mean / (raw.C.Length / 3) - 90.0) / 60.0, 0.0, 1.0);   // (only when it is bright there)
		}
		_dress = new Dressing(body, g, ink, g.Read, rest, under);
		Dark = _dress.Dark;
		_soft = new float[raw.W * raw.H * 4];
		float[] light = GlassBack.ToLight;
		for (int y = 0, i = 0, o = 0; y < raw.H; y++)
		{
			Dressing.Row row = _dress.At(Up((y + 0.5f) / raw.H));
			for (int x = 0; x < raw.W; x++, i += 3, o += 4)
			{
				_dress.Do(Vector128.Create(raw.C[i + 2], raw.C[i + 1], raw.C[i], 0f), row, light).CopyTo(_soft, o);
			}
		}
	}

	// The soft picture alone, to be stretched over the pane.
	internal unsafe BitmapSource Soft()
	{
		byte[] px = new byte[_sw * _sh * 4];
		for (int i = 0; i < px.Length; i += 4)
		{
			(px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)(_soft[i] + 0.5f), (byte)(_soft[i + 1] + 0.5f), (byte)(_soft[i + 2] + 0.5f), 255);
		}
		BitmapSource b = BitmapSource.Create(_sw, _sh, 96.0, 96.0, PixelFormats.Bgr32, null, px, _sw * 4);
		b.Freeze();
		return b;
	}

	private static float Up(float y) => MathF.Exp(-y / 0.18f);

	internal static double[]? QaTimes;

	// A picture of the pane for a panel that covers this part of it (pixels of the screen), round and scale being those of the
	// panel. edge: with the lens and the band. Frozen; nothing of it is kept here.
	internal unsafe BitmapSource Cut(int x, int y, int w, int h, double round, double scale, bool edge = true)
	{
		fixed (byte* kept = _sharp)
		{
			return Cut(x, y, w, h, round, scale, edge, kept, _shw, _shh, _shw * 4);
		}
	}

	// The whole pane for a panel of another size.
	internal BitmapSource Resized(int w, int h, double round, double scale) => new GlassPane(this, w, h).Cut(0, 0, w, h, round, scale);

	private GlassPane(GlassPane of, int w, int h)
	{
		(W, H, Glass, Dark, _soft, _sw, _sh, _dress) = (w, h, of.Glass, of.Dark, of._soft, of._sw, of._sh, of._dress);
	}

	// On a screen of 150 % and more it has a pixel for each DIP and is drawn larger: nearly all of it is soft, and it would cost twice or
	// four times as much.
	internal unsafe BitmapSource Cut(int x, int y, int w, int h, double round, double scale, bool edge, byte* sharp, int sharpWide, int sharpTall, int stride)
	{
		float k = scale > 1.3 ? (float)(1.0 / scale) : 1f;
		(int pw, int ph, scale) = (Math.Max(2, (int)Math.Round(w * k)), Math.Max(2, (int)Math.Round(h * k)), scale * k);
		byte* px = (byte*)NativeMemory.Alloc((nuint)((long)pw * ph * 4));   // (not from the collected memory: a picture of a whole panel would stay there as an empty place)
		try
		{
			long start = System.Diagnostics.Stopwatch.GetTimestamp();
			float lens = sharp != null ? (float)(Glass.LensWide * scale) : 0f, deep = Math.Min(Math.Max(lens, (float)(Glass.BandWide * scale)), Math.Min(pw, ph) * 0.5f);
			Outline.Corner? corner = edge && deep >= 1f ? Outline.CornerOf(round * scale, deep, pw, ph) : null;
			(nint to, nint from) = ((nint)px, (nint)sharp);
			Shared(ph, (long)pw * ph >= 60000L, (a, b) =>
			{
				Fill((uint*)to, x * k, y * k, pw, ph, W * k, H * k, a, b);
				if (corner != null)
				{
					Ring((uint*)to, x * k, y * k, pw, ph, W * k, H * k, scale, (byte*)from, sharpWide, sharpTall, stride, lens, deep, corner, a, b);
				}
			});
			long drawn = System.Diagnostics.Stopwatch.GetTimestamp();
			BitmapSource b = BitmapSource.Create(pw, ph, 96.0, 96.0, PixelFormats.Bgr32, null, (nint)px, pw * ph * 4, pw * 4);
			b.Freeze();
			if (QaTimes != null)
			{
				QaTimes[0] += System.Diagnostics.Stopwatch.GetElapsedTime(start, drawn).TotalMilliseconds;
				QaTimes[1] += System.Diagnostics.Stopwatch.GetElapsedTime(drawn).TotalMilliseconds;
			}
			return b;
		}
		finally
		{
			NativeMemory.Free(px);
		}
	}

	internal static bool QaAlone;   // (a test compares the two)

	// The rows of a picture by this thread and, for a large one, a second. Each takes the next few that nobody has: if the other core is
	// busy this one does them all and waits for nobody. At the end it waits only for the few rows the other one is at.
	private static void Shared(int rows, bool two, Action<int, int> some)
	{
		int next = 0, at = 0;
		const int step = 32;
		void Take()
		{
			for (int from; (from = Interlocked.Add(ref next, step) - step) < rows;)
			{
				some(from, Math.Min(rows, from + step));
			}
		}
		Exception? wrong = null;
		if (two && !QaAlone && Environment.ProcessorCount > 2)
		{
			ThreadPool.UnsafeQueueUserWorkItem(_ =>
			{
				Interlocked.Increment(ref at);   // (before it looks for rows: who sees none at work may free the picture)
				try
				{
					Take();
				}
				catch (Exception ex)
				{
					wrong = ex;
				}
				finally
				{
					Interlocked.Decrement(ref at);
				}
			}, null);
		}
		try
		{
			Take();
		}
		finally
		{
			Interlocked.Add(ref next, rows);   // (after a fault here the other one finds nothing more)
			SpinWait wait = default;
			while (Volatile.Read(ref at) != 0)
			{
				wait.SpinOnce(-1);
			}
		}
		if (wrong != null)
		{
			throw new InvalidOperationException(wrong.Message, wrong);
		}
	}

	// One step of 255, so that a large soft area has no bands: which way a value between two steps is rounded changes from pixel to pixel.
	private static readonly float[] Noise = MakeNoise();

	private static float[] MakeNoise()
	{
		float[] n = new float[64 * 64];
		for (int i = 0; i < n.Length; i++)
		{
			double v = 0.06711056 * (i % 64) + 0.00583715 * (i / 64);
			v = 52.9829189 * (v - Math.Floor(v));
			n[i] = (float)(v - Math.Floor(v));
		}
		return n;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static uint Packed(Vector128<float> c)
	{
		if (Sse2.IsSupported)
		{
			Vector128<int> whole = Sse2.ConvertToVector128Int32WithTruncation(c);
			return Sse2.PackUnsignedSaturate(Sse2.PackSignedSaturate(whole, whole), Vector128<short>.Zero).AsUInt32().ToScalar() | 0xFF000000u;
		}
		Vector128<int> i = Vector128.ConvertToInt32(Vector128.Min(Vector128.Max(c, Vector128<float>.Zero), Vector128.Create(255f)));
		Vector128<short> s = Vector128.Narrow(i, i);
		return Vector128.Narrow(s, s).AsUInt32().ToScalar() | 0xFF000000u;
	}

	// first, end: these rows of it.
	private unsafe void Fill(uint* to, float x, float y, int w, int h, float wide, float tall, int first, int end)
	{
		int[] at = ArrayPool<int>.Shared.Rent(w);
		float[] part = ArrayPool<float>.Shared.Rent(w), row = ArrayPool<float>.Shared.Rent(_sw * 4);
		float grain = (float)Glass.Grain;
		int run = (int)MathF.Ceiling(wide / _sw) + 1;
		try
		{
			for (int i = 0; i < w; i++)
			{
				float u = Math.Clamp((x + i + 0.5f) * _sw / wide - 0.5f, 0f, _sw - 1.001f);
				(at[i], part[i]) = ((int)u * 4, u - (int)u);
			}
			fixed (float* soft = _soft, line = row, noise = Noise, share = part)
			fixed (int* from = at)
			{
				for (int j = first; j < end; j++)
				{
					float v = Math.Clamp((y + j + 0.5f) * _sh / tall - 0.5f, 0f, _sh - 1.001f);
					int top = (int)v;
					Vector128<float> down = Vector128.Create(v - top);
					float* a = soft + top * _sw * 4, b = a + _sw * 4;
					for (int i = 0; i < _sw * 4; i += 4)
					{
						Vector128<float> one = Vector128.Load(a + i);
						Vector128.Store(one + (Vector128.Load(b + i) - one) * down, line + i);
					}
					// from one soft pixel to the next the colour goes in even steps
					float* n = noise + ((j & 63) << 6);
					uint* o = to + (long)j * w;
					for (int i = 0; i < w;)
					{
						// (outside the middles of the first and the last one it stays as it is)
						int cell = from[i], stop = i + 1 < w && share[i + 1] == share[i] ? i + 1 : Math.Min(w, i + run);
						while (stop > i + 1 && (from[stop - 1] != cell || share[stop - 1] == share[stop - 2]))
						{
							stop--;
						}
						Vector128<float> left = Vector128.Load(line + cell), way = Vector128.Load(line + cell + 4) - left, now = left + way * share[i], each = way * (_sw / wide);
						for (; i < stop; i++, now += each)
						{
							o[i] = Packed(now + Vector128.Create(0.5f + (n[i & 63] - 0.5f) * grain));
						}
					}
				}
			}
		}
		finally
		{
			ArrayPool<int>.Shared.Return(at);
			ArrayPool<float>.Shared.Return(part);
			ArrayPool<float>.Shared.Return(row);
		}
	}

	private unsafe void Ring(uint* to, float x, float y, int w, int h, float wide, float tall, double scale, byte* sharp, int sharpWide, int sharpTall, int stride, float lens, float deep, Outline.Corner corner, int first, int end)
	{
		float bend = (float)(Glass.LensBend * scale), mix = (float)Glass.LensMix, band = (float)(Glass.BandWide * scale), dark = (float)Glass.BandDark;
		float[] light = GlassBack.ToLight;
		int size = corner.Size, rows = (int)MathF.Ceiling(deep);
		float kx = sharpWide / wide, ky = sharpTall / tall, endX = sharpWide - 1.001f, endY = sharpTall - 1.001f;
		Dressing.Row row = default;
		// along the straight edges everything that comes from the depth is the same for every pixel
		Depth* depths = stackalloc Depth[rows];
		for (int i = 0; i < rows; i++)
		{
			depths[i] = At(i + 0.5f);
		}
		for (int j = first; j < end; j++)
		{
			int jj = Math.Min(j, h - 1 - j);   // from the nearer end
			float ny = j < h - 1 - j ? 1f : -1f;
			row = _dress.At(Up((y + j + 0.5f) / tall));
			if (jj < size)
			{
				for (int i = 0; i < size; i++)
				{
					int at = jj * size + i;
					float d = corner.Away[at];
					if (d > -1f && d < deep)
					{
						Put(i, j, d, corner.X[at], corner.Y[at] * ny);
						Put(w - 1 - i, j, d, -corner.X[at], corner.Y[at] * ny);
					}
				}
				if (jj < rows)
				{
					Along(to + (long)j * w + size, w - 2 * size, size, j, 1, depths + jj, 0, 0f, ny);
				}
			}
			else
			{
				Along(to + (long)j * w, rows, 0, j, 1, depths, 1, 1f, 0f);
				Along(to + (long)j * w + w - 1, rows, w - 1, j, -1, depths, 1, -1f, 0f);
			}
		}

		// What a pixel so far from the edge gets.
		Depth At(float d)
		{
			float t = lens > 0f && d < lens ? 1f - Math.Max(d, 0f) / lens : 0f;
			return new Depth(bend * t * t, mix * (t < 0.5f ? 2f * t * (1.5f - t) : 1f), 0.3f * t, d < band ? 1f - dark * (1f - Math.Max(d, 0f) / band) : 1f);   // (half of the sharp picture from the edge to the middle of the lens, and none where it ends)
		}

		// d: how far from the edge; (nx, ny): straight inwards from there.
		void Put(int i, int j, float d, float nx, float ny)
		{
			Depth one = At(d);
			Along(to + (long)j * w + i, 1, i, j, 1, &one, 0, nx, ny);
		}

		// So many pixels from (i, j) on, each of them a step to the right or the left of the one before it, and deep steps deeper.
		void Along(uint* at, int many, int i, int j, int step, Depth* of, int deeper, float nx, float ny)
		{
			Dressing.Row lit = row;
			Dressing dress = _dress;
			Vector128<float> half = Vector128.Create(0.5f);
			for (; many > 0; many--, at += step, i += step, of += deeper)
			{
				Vector128<float> c = One((byte*)at);   // (the soft body is there already, grain and all)
				if (of->Mix > 0f)
				{
					float sx = Within((x + i + 0.5f + nx * of->Far) * kx - 0.5f, endX), sy = Within((y + j + 0.5f + ny * of->Far) * ky - 0.5f, endY);
					int left = float.ConvertToIntegerNative<int>(sx), top = float.ConvertToIntegerNative<int>(sy);
					Vector128<float> s = dress.Do(Between(sharp + (long)top * stride + left * 4, stride, sx - left, sy - top), lit, light, of->Free);
					c += (s - c) * of->Mix;
				}
				*at = Packed(c * of->Keep + half);
			}
		}
	}

	private readonly record struct Depth(float Far, float Mix, float Free, float Keep);

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static float Within(float v, float end) => v > 0f ? v < end ? v : end : 0f;

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static unsafe Vector128<float> Between(byte* p, int stride, float u, float v)
	{
		Vector128<float> a = One(p), b = One(p + stride);
		a += (One(p + 4) - a) * u;
		b += (One(p + stride + 4) - b) * u;
		return a + (b - a) * v;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static unsafe Vector128<float> One(byte* q)
	{
		if (Sse41.IsSupported)
		{
			return Sse2.ConvertToVector128Single(Sse41.ConvertToVector128Int32(Vector128.CreateScalarUnsafe(*(uint*)q).AsByte()));
		}
		return Vector128.Create((float)q[0], q[1], q[2], 0f);
	}

	// ----- the rim

	// A dark pixel outside, and just inside it a line of light, strongest above, a little weaker at the foot and faint along the
	// sides. It does not move with the pointer. Lines of whole pixels of the screen. top, foot: this piece of the pane has that
	// end (the search draws its pane in pieces).
	internal static void Edge(DrawingContext dc, Rect at, double r, bool dark, double scale, MacGlass g, bool top = true, bool foot = true, double light = 1.0)
	{
		double line = Math.Max(1.0, Math.Floor(scale + 0.25)) / scale;
		if (at.Width < 6.0 * line || at.Height < 6.0 * line)
		{
			return;
		}
		SolidColorBrush outer = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255.0 * g.RimOuter), 0, 0, 0));
		dc.DrawGeometry(null, Line(outer, line), Outline.Of(Inside(at, line * 0.5), Math.Max(0.0, r - line * 0.5)));
		(double up, double side, double down) = dark ? (g.RimTop, g.RimSide, g.RimFoot) : (0.95, 0.60, 0.75);   // (on a light pane the same strength would hardly be seen)
		double turn = Math.Min(Math.Max(r * Outline.Reach, 12.0), at.Height * 0.45) / at.Height;
		LinearGradientBrush b = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0.0, at.Top), EndPoint = new Point(0.0, at.Bottom) };
		void Stop(double share, double where) => b.GradientStops.Add(new GradientStop(ColorThemes.Light((byte)Math.Round(255.0 * share * light), Color.FromRgb(0xFF, 0xFA, 0xF4)), where));
		Stop(top ? up : side, 0.0);
		Stop(side, turn);
		Stop(side, 1.0 - turn);
		Stop(foot ? down : side, 1.0);
		dc.DrawGeometry(null, Line(b, line), Outline.Of(Inside(at, line * 1.5), Math.Max(0.0, r - line * 1.5)));

		static Rect Inside(Rect a, double by) => new Rect(a.X + by, a.Y + by, a.Width - 2.0 * by, a.Height - 2.0 * by);
		static Pen Line(Brush b, double wide)
		{
			b.Freeze();
			Pen p = new Pen(b, wide);
			p.Freeze();
			return p;
		}
	}
}

internal static partial class GlassBack
{
	// The brightness (of 1) a grey of so much light is written as.
	internal static double Seen(double light) => FromLinear(light) / 255.0;

	// Why every pane of the new glass is plain at the moment: Windows' switch for transparency is off, the desktop is a remote one,
	// a game is in front, or the shell saves power. (High contrast and the user's own choice: Kind; a slow copy: Behind.)
	private static bool Plain(AppSettings s) => MacTokens.IsNew(s) && (SystemParameters.IsRemoteSession || Slipstream.Resting || Lite.On || !SeesThrough);

	// The same for the bars, which have a setting of their own.
	internal static bool BarsPlain => Plain(SettingsStore.FastSnapshot);

	// Windows has said that one of its settings changed.
	internal static void LookAgain() => _seesAt = long.MinValue / 2;

	internal static bool? QaSeesThrough;

	internal static bool QaLive;   // (a test measures the real copy of the screen)

	private static bool _sees = true;

	private static long _seesAt = long.MinValue / 2;

	// Windows' switch, read again after a second at the earliest.
	private static bool SeesThrough
	{
		get
		{
			if (SettingsStore.ReadOnlyDiagnostics)
			{
				return QaSeesThrough ?? true;
			}
			long now = Environment.TickCount64;
			if (now - _seesAt >= 1000L)
			{
				(_sees, _seesAt) = (Win7StartMenu.ReadEnableTransparency(), now);
			}
			return _sees;
		}
	}

	// The glass for a panel at this place of the screen (pixels), with its first picture; null keeps the plain body. round: its
	// corner in DIP. clear: for a card that shows more of what is behind it.
	internal static unsafe GlassPane? PaneBehind(Rectangle at, Brush? body, double round, double scale, bool clear = false, bool soft = false)
	{
		string kind = Kind;
		if (kind == SolidId || at.Width < 8 || at.Height < 8 || Tone(body) is not Color tint || Environment.TickCount64 < _restUntil)
		{
			return null;
		}
		long start = System.Diagnostics.Stopwatch.GetTimestamp();
		try
		{
			MacSet t = MacTokens.Now;
			MacGlass g = Tuned(clear || kind == ClearId ? t.GlassClear : t.GlassRegular);
			long copied = 0L;
			GlassPane Made(byte* bits, int w, int h, int stride)
			{
				copied = System.Diagnostics.Stopwatch.GetTimestamp();
				Small raw = Shrink(bits, w, h, stride, Math.Max(1, (int)Math.Round(g.Shrink * scale * w / at.Width)));
				Blur(raw, g.Radius);
				GlassPane p = new GlassPane(raw, at.Width, at.Height, g, tint, FloorInk(t), t.Rest);
				p.First = soft ? null : new GlassPane.Piece(p.Cut(0, 0, at.Width, at.Height, round, scale, true, bits, w, h, stride), new GlassPane.Spot(0, 0, at.Width, at.Height, round, scale));
				return p;
			}
			GlassPane? made = null;
			if (QaScreen != null && !QaLive)
			{
				// (the pretended screen has one pixel for each DIP)
				if (QaScreen(new Rectangle(at.X, at.Y, (int)Math.Round(at.Width / scale), (int)Math.Round(at.Height / scale))) is BitmapSource picture)
				{
					byte[] bytes = Bytes(picture);
					fixed (byte* b = bytes)
					{
						made = Made(b, picture.PixelWidth, picture.PixelHeight, picture.PixelWidth * 4);
					}
				}
			}
			else
			{
				WithScreen(at, bits => made = Made(bits, at.Width, at.Height, at.Width * 4));
			}
			LastWorkMs = copied == 0L ? 0.0 : System.Diagnostics.Stopwatch.GetElapsedTime(copied).TotalMilliseconds;
			return made;
		}
		catch (Exception ex)
		{
			Logger.Log("Glass: " + ex.Message);
			_restUntil = Environment.TickCount64 + 60000;
			return null;
		}
		finally
		{
			Timed(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds, at);
		}
	}

	// The glass of a bar from the wallpaper, for the whole strip of its screen. The sharp picture for its edge is kept at half the size:
	// an island of the bar gets wider while it is there, and a wallpaper is soft enough.
	private static unsafe GlassPane PaneOfWallpaper(string? path, int position, Color desktop, Rectangle monitor, Rectangle strip, Color body, MacSet t)
	{
		MacGlass g = t.GlassRegular;
		Small half = Wallpaper(path, position, desktop, monitor, strip, 2);
		byte[] sharp = new byte[half.W * half.H * 4];
		for (int i = 0, o = 0; i < half.C.Length; i += 3, o += 4)
		{
			(sharp[o], sharp[o + 1], sharp[o + 2]) = ((byte)half.C[i + 2], (byte)half.C[i + 1], (byte)half.C[i]);
		}
		Small raw;
		fixed (byte* b = sharp)
		{
			raw = Shrink(b, half.W, half.H, half.W * 4, g.Shrink / 2);
		}
		Blur(raw, g.Radius);
		return new GlassPane(raw, strip.Width, strip.Height, Tuned(g), body, FloorInk(t), t.Rest, sharp, half.W, half.H);
	}

	// The glass of a bar from what lies under it. inTime: asked when the copy is through; no: it may show the bar itself.
	internal static unsafe GlassPane? PaneUnder(Rectangle strip, Color body, double scale, MacSet t, Func<bool> inTime)
	{
		try
		{
			MacGlass g = Tuned(t.GlassRegular);
			GlassPane? made = null;
			WithScreen(strip, bits =>
			{
				if (!inTime())
				{
					return;
				}
				Small raw = Shrink(bits, strip.Width, strip.Height, strip.Width * 4, Math.Max(1, (int)Math.Round(g.Shrink * scale)));
				Blur(raw, g.Radius);
				// (an island that gets wider while it is there wants its edge again: half the size is enough for that)
				(int hw, int hh) = (strip.Width / 2, strip.Height / 2);
				byte[] sharp = new byte[hw * hh * 4];
				for (int y = 0; y < hh; y++)
				{
					byte* a = bits + y * 2L * strip.Width * 4, b = a + strip.Width * 4L;
					for (int x = 0, o = y * hw * 4; x < hw * 4; x++, o++)
					{
						int i = (x >> 2) * 8 + (x & 3);
						sharp[o] = (byte)((a[i] + a[i + 4] + b[i] + b[i + 4] + 2) >> 2);
					}
				}
				made = new GlassPane(raw, strip.Width, strip.Height, g, body, FloorInk(t), t.Rest, sharp, hw, hh);
			});
			return made;
		}
		catch (Exception ex)
		{
			Logger.Log("Glass under a bar: " + ex.Message);
			return null;
		}
	}

	// A test can try other numbers without a build: "Light=0.6 Veil=0.05".
	private static MacGlass Tuned(MacGlass g)
	{
		if (!SettingsStore.ReadOnlyDiagnostics || Environment.GetEnvironmentVariable("WIN81LAYER_GLASS") is not { Length: > 0 } how)
		{
			return g;
		}
		double Of(string name, double now)
		{
			foreach (string part in how.Split(' '))
			{
				if (part.StartsWith(name + "=", StringComparison.Ordinal))
				{
					return double.Parse(part[(name.Length + 1)..], System.Globalization.CultureInfo.InvariantCulture);
				}
			}
			return now;
		}
		return g with { Light = Of("Light", g.Light), Veil = Of("Veil", g.Veil), Tint = Of("Tint", g.Tint), Saturation = Of("Saturation", g.Saturation), LensWide = Of("LensWide", g.LensWide), LensBend = Of("LensBend", g.LensBend), LensMix = Of("LensMix", g.LensMix), BandDark = Of("BandDark", g.BandDark), RimTop = Of("RimTop", g.RimTop), RimFoot = Of("RimFoot", g.RimFoot), RimSide = Of("RimSide", g.RimSide), RimOuter = Of("RimOuter", g.RimOuter) };
	}

	// The faintest letters that stand on a pane.
	internal static Color FloorInk(MacSet t) => t.Rest ? t.Ink2.Color : t.Ink3.Color;

	private static byte[] Bytes(BitmapSource picture)
	{
		BitmapSource p = picture.Format == PixelFormats.Bgr32 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgr32, null, 0.0);
		byte[] bytes = new byte[p.PixelWidth * p.PixelHeight * 4];
		p.CopyPixels(bytes, p.PixelWidth * 4, 0);
		return bytes;
	}

	private unsafe delegate void OnBits(byte* bits);

	// What is on the screen there, for as long as the call lasts.
	internal static unsafe void QaCopy(Rectangle at) => WithScreen(at, static _ => { });

	private static unsafe bool WithScreen(Rectangle at, OnBits then)
	{
		nint screen = GetDC(0);
		if (screen == 0)
		{
			return false;
		}
		nint mem = 0, dib = 0, old = 0;
		try
		{
			mem = CreateCompatibleDC(screen);
			BITMAPINFOHEADER head = new BITMAPINFOHEADER { Size = 40, Width = at.Width, Height = -at.Height, Planes = 1, BitCount = 32 };
			dib = CreateDIBSection(screen, ref head, 0, out nint bits, 0, 0);
			if (mem == 0 || dib == 0)
			{
				return false;
			}
			old = SelectObject(mem, dib);
			if (!BitBlt(mem, 0, 0, at.Width, at.Height, screen, at.X, at.Y, 0x00CC0020))
			{
				return false;
			}
			GdiFlush();
			then((byte*)bits);
			return true;
		}
		finally
		{
			if (old != 0) SelectObject(mem, old);
			if (dib != 0) DeleteObject(dib);
			if (mem != 0) DeleteDC(mem);
			ReleaseDC(0, screen);
		}
	}
}
