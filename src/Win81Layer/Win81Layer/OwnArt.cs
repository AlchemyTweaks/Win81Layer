#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Win81Layer;

// Desktop pictures of the launcher's own. Each is a formula and no file: it is worked out for the exact size of the screen, in
// linear light and with a grain finer than one step of colour, so no gradient shows bands. Nothing is ever set by itself: only
// a click in PC settings does, and what was there before is kept for "Put back".
internal static class OwnArt
{
	internal sealed record Art(string Id, string Name, bool Dark, Func<float, float, float, float, Vector3> At);

	internal static readonly Art[] All =
	{
		new("ember", "Ember", true, Ember),
		new("dunes", "Dunes", true, Dunes),
		new("dusk", "Dusk", true, Dusk),
		new("silk", "Silk", true, (x, y, a, p) => Silk(x, y, a, SilkDark)),
		new("glass", "Glass", true, Glass),
		new("sea", "Night sea", true, Sea),
		new("orbit", "Orbit", true, Orbit),
		new("graphite", "Graphite", true, Graphite),
		new("morning", "Morning", false, Morning),
		new("porcelain", "Porcelain", false, (x, y, a, p) => Silk(x, y, a, SilkLight)),
		new("paper", "Paper", false, Paper),
		new("sand", "Sand", false, Sand)
	};

	internal static Art? Of(string id) => All.FirstOrDefault(a => a.Id == id);

	// x runs to the aspect, y from 0 at the top to 1; the last number is the size of one point.
	internal static byte[] Pixels(Art art, int width, int height)
	{
		byte[] all = new byte[width * height * 4];
		float aspect = (float)width / height, step = 1f / height;
		Parallel.For(0, height, y =>
		{
			uint seed = (uint)(y * 7919 + 17);
			int i = y * width * 4;
			for (int x = 0; x < width; x++, i += 4)
			{
				Vector3 c = Vector3.Clamp(art.At((x + 0.5f) * step, (y + 0.5f) * step, aspect, step), Vector3.Zero, Vector3.One);
				// two throws of a die between -0.5 and 0.5: the eye sees the colour between two steps
				seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
				float grain = ((seed & 0xFFFF) / 65535f + (seed >> 16) / 65535f) - 1f;
				all[i] = Byte(c.Z, grain);
				all[i + 1] = Byte(c.Y, grain);
				all[i + 2] = Byte(c.X, grain);
				all[i + 3] = 255;
			}
		});
		return all;
	}

	internal static BitmapSource Picture(Art art, int width, int height)
	{
		BitmapSource b = BitmapSource.Create(width, height, 96.0, 96.0, PixelFormats.Bgr32, null, Pixels(art, width, height), width * 4);
		b.Freeze();
		return b;
	}

	private static byte Byte(float linear, float grain)
	{
		float s = linear <= 0.0031308f ? linear * 12.92f : 1.055f * MathF.Pow(linear, 1f / 2.4f) - 0.055f;
		return (byte)Math.Clamp((int)MathF.Round(s * 255f + grain * 0.9f), 0, 255);
	}

	// ----- the tools

	private static Vector3 C(int rgb)
	{
		static float L(int v)
		{
			float s = v / 255f;
			return s <= 0.04045f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f);
		}
		return new Vector3(L(rgb >> 16 & 255), L(rgb >> 8 & 255), L(rgb & 255));
	}

	private static Vector3 Mix(Vector3 a, Vector3 b, float t) => a + (b - a) * Math.Clamp(t, 0f, 1f);

	private static float Smooth(float from, float to, float v)
	{
		float t = Math.Clamp((v - from) / (to - from), 0f, 1f);
		return t * t * (3f - 2f * t);
	}

	private static float Rough(int n)
	{
		uint h = (uint)n * 374761393u;
		h = (h ^ h >> 13) * 1274126177u;
		return ((h ^ h >> 16) & 0xFFFFFF) / 16777215f;
	}

	private static float Noise(float x)
	{
		int i = (int)MathF.Floor(x);
		float t = x - i;
		t = t * t * t * (t * (t * 6f - 15f) + 10f);
		return Rough(i) + (Rough(i + 1) - Rough(i)) * t;
	}

	private static float Noise(float x, float y)
	{
		int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y);
		float u = x - i, v = y - j;
		u = u * u * u * (u * (u * 6f - 15f) + 10f);
		v = v * v * v * (v * (v * 6f - 15f) + 10f);
		float a = Rough(i + j * 57), b = Rough(i + 1 + j * 57), c = Rough(i + (j + 1) * 57), d = Rough(i + 1 + (j + 1) * 57);
		return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
	}

	// A line of hills: big forms with smaller ones on them.
	private static float Ridge(float x, int seed, float wide, float high) => high * (Noise(x / wide + seed * 13.7f) * 0.72f + Noise(x / wide * 2.3f + seed * 5.1f) * 0.22f + Noise(x / wide * 5.1f + seed * 3.3f) * 0.06f);

	private static float Glow(float x, float y, float cx, float cy, float size)
	{
		float d2 = (x - cx) * (x - cx) + (y - cy) * (y - cy);
		return MathF.Exp(-d2 / (size * size));
	}

	// ----- the pictures

	private static readonly Vector3[] EmberC = { C(0x120D0C), C(0x2A1613), C(0x7A2E1C), C(0xE07A35), C(0xFFC987) };

	// Glowing folds out of the dark.
	private static Vector3 Ember(float x, float y, float a, float p)
	{
		Vector3 c = Mix(EmberC[0], EmberC[1], Smooth(0f, 1.1f, y) * 0.8f);
		for (int i = 0; i < 5; i++)
		{
			float u = x / a, line = 0.86f - i * 0.115f + 0.20f * MathF.Sin(u * 2.6f + i * 0.42f + 0.6f) - 0.34f * u * (1f - i * 0.10f) + 0.05f * MathF.Sin(u * 6.1f - i * 0.9f);
			float d = y - line, fold = d > 0f ? MathF.Exp(-d * (5.2f + i * 1.3f)) : MathF.Exp(d * 90f);
			float heat = fold * (0.30f + 0.70f * Smooth(0.05f, 0.95f, u + 0.12f * i)) * (1f - i * 0.13f);
			Vector3 glow = heat < 0.5f ? Mix(Vector3.Zero, EmberC[2], heat * 2f) : Mix(EmberC[2], EmberC[3], heat * 2f - 1f);
			if (d > -p)
			{
				c = Vector3.Lerp(c, c * 0.42f, Smooth(0f, 0.012f, d) * 0.55f);
			}
			c += glow * 0.82f + EmberC[4] * MathF.Exp(-MathF.Abs(d) * 420f) * 0.30f * Smooth(0.25f, 1f, u);
		}
		return c * (1f - 0.35f * Smooth(0.4f, 1.1f, MathF.Abs(x / a - 0.55f) + MathF.Abs(y - 0.55f) * 0.6f));
	}

	private static Vector3 Hills(float x, float y, float p, Vector3 sky, Vector3 far, Vector3 near, int layers, float top, float deep, int seed, float rim, Vector3 light, float mist)
	{
		Vector3 c = sky;
		for (int i = 0; i < layers; i++)
		{
			float t = i / (float)(layers - 1), h = top + deep * t - Ridge(x, seed + i, 0.62f - 0.18f * t, 0.20f + 0.07f * t) + 0.10f;
			float over = Smooth(-p, p, y - h);
			if (over <= 0f)
			{
				continue;
			}
			float down = y - h;
			Vector3 body = Mix(far, near, MathF.Pow(t, 0.72f));
			body = Mix(body, Mix(far, sky, 0.35f), Smooth(0.02f, 0.30f, down) * mist * (1f - t * 0.6f));
			body += light * (rim * MathF.Exp(-down * 46f) * (1f - t * 0.7f));
			c = Mix(c, body, over);
		}
		return c;
	}

	private static readonly Vector3[] DuskC = { C(0x1E2136), C(0x6B4A63), C(0xE9A06C), C(0xFFD9A8), C(0x8A5F6E), C(0x15131F), C(0xFFE9C9) };

	private static Vector3 Dusk(float x, float y, float a, float p)
	{
		Vector3 sky = Mix(Mix(DuskC[0], DuskC[1], Smooth(-0.05f, 0.42f, y)), DuskC[2], Smooth(0.16f, 0.62f, y));
		float sx = a * 0.66f, sy = 0.47f;
		sky += DuskC[3] * (Glow(x, y, sx, sy, 0.34f) * 0.34f + Glow(x, y, sx, sy, 0.12f) * 0.20f);
		float d = MathF.Sqrt((x - sx) * (x - sx) + (y - sy) * (y - sy));
		sky = Mix(sky, DuskC[6], Smooth(0.0555f + p, 0.0555f - p, d));
		return Hills(x, y, p, sky, DuskC[4], DuskC[5], 6, 0.56f, 0.46f, 3, 0.05f, DuskC[2], 0.42f);
	}

	private static readonly Vector3[] MorningC = { C(0xDCE6EA), C(0xF7EFE2), C(0xFFFBF2), C(0xC4D2CC), C(0x56705F), C(0xFFF6E4) };

	private static Vector3 Morning(float x, float y, float a, float p)
	{
		Vector3 sky = Mix(MorningC[0], MorningC[1], Smooth(0f, 0.6f, y));
		sky = Mix(sky, MorningC[2], Glow(x, y, a * 0.30f, 0.34f, 0.40f) * 0.85f);
		return Hills(x, y, p, sky, MorningC[3], MorningC[4], 6, 0.50f, 0.50f, 21, 0.05f, MorningC[5], 0.95f);
	}

	private static readonly Vector3[] DunesC = { C(0x171419), C(0x40303A), C(0xC98A5B), C(0x5A3A33), C(0x1A1216), C(0xF0B989) };

	// Two sides to each dune: one in the light, one in its own shadow.
	private static Vector3 Dunes(float x, float y, float a, float p)
	{
		Vector3 c = Mix(DunesC[0], DunesC[1], Smooth(0f, 0.55f, y));
		c += DunesC[5] * Glow(x, y, a * 0.84f, 0.40f, 0.42f) * 0.16f;
		for (int i = 0; i < 4; i++)
		{
			float u = x / a, mid = 0.30f + 0.19f * i + 0.10f * MathF.Sin(i * 2.4f), crest = 0.50f + i * 0.135f - (0.17f - i * 0.02f) * MathF.Exp(-MathF.Pow((u - mid) / (0.30f + 0.03f * i), 2f)) + 0.03f * MathF.Sin(u * 5f + i * 1.7f);
			float over = Smooth(-p, p, y - crest);
			if (over <= 0f)
			{
				continue;
			}
			float down = y - crest, edge = mid + 0.10f * MathF.Sin(down * 7f + i) + down * (0.55f - 0.12f * i);
			float lit = Smooth(edge - 0.008f - down * 0.22f, edge + 0.008f + down * 0.22f, u);
			Vector3 light = Mix(DunesC[2], DunesC[3], Smooth(0f, 0.55f, down * (1.15f + 0.2f * i)) * 0.9f), shade = Mix(DunesC[3], DunesC[4], Smooth(-0.05f, 0.22f, down));
			float ripple = 1f + 0.035f * MathF.Sin((down * 150f) + 7f * MathF.Sin(x * 5f + i)) * Smooth(0.03f, 0.2f, down) * lit;
			Vector3 body = Mix(shade, light, lit) * ripple * (0.62f + 0.13f * i);
			body += DunesC[5] * MathF.Exp(-down * 120f) * 0.16f * lit;
			c = Mix(c, body, over);
		}
		return c;
	}

	private sealed record Cloth(Vector3 Low, Vector3 High, Vector3 Shine, float Deep, float Spark);

	private static readonly Cloth SilkDark = new(C(0x1A1013), C(0x8A4340), C(0xFFD2B0), 0.62f, 0.22f), SilkLight = new(C(0xCFC4BC), C(0xF7F2ED), C(0xFFFFFF), 0.22f, 0.16f);

	private static float Fold(float x, float y)
	{
		float w = 0.9f * MathF.Sin(x * 1.1f + y * 0.9f + 0.4f) + 0.45f * MathF.Sin(y * 2.3f - x * 1.2f + 1.3f), u = y * 2.2f - x * 1.15f;
		return 0.50f * MathF.Sin(u * 2f + w * 1.25f) + 0.30f * MathF.Sin(u * 4.3f + w * 1.9f + 1f + 0.8f * x) + 0.16f * MathF.Sin(u * 7.9f + w * 3.1f + 2.2f * x + 0.6f) + 0.05f * MathF.Sin(u * 14f + w * 5f + 3f * x);
	}

	private static readonly Vector3 SilkTo = Vector3.Normalize(new Vector3(-0.38f, -0.62f, 0.69f)), SilkHalf = Vector3.Normalize(SilkTo + Vector3.UnitZ);

	private static Vector3 Silk(float x, float y, float a, Cloth k)
	{
		const float e = 0.003f;
		float h = Fold(x, y), dx = (Fold(x + e, y) - h) / e, dy = (Fold(x, y + e) - h) / e;
		Vector3 n = Vector3.Normalize(new Vector3(-dx * 0.34f, -dy * 0.34f, 1f));
		float lit = Math.Max(0f, Vector3.Dot(n, SilkTo)), shine = MathF.Pow(Math.Max(0f, Vector3.Dot(n, SilkHalf)), 18f);
		Vector3 c = Mix(k.Low, k.High, 0.25f * Smooth(-1f, 1f, h) + 0.75f * MathF.Pow(lit, 1.3f)) * (1f - k.Deep * (1f - lit));
		return (c + k.Shine * (shine * k.Spark)) * (1f - 0.25f * Smooth(0.5f, 1.25f, MathF.Abs(x / a - 0.5f) + MathF.Abs(y - 0.5f)));
	}

	private static readonly Vector3[] GlassC = { C(0x1B1720), C(0x40283A), C(0xE88C5A), C(0xC45468), C(0x7C5CA8), C(0xF4C27A), C(0x4E6C8E) };

	// Lenses lying on each other, each with its light edge and its shade on what is below.
	private static Vector3 Glass(float x, float y, float a, float p)
	{
		Vector3 c = Mix(GlassC[0], GlassC[1], Smooth(0f, 1.2f, y * 0.7f + x / a * 0.5f));
		for (int i = 0; i < 5; i++)
		{
			float t = i / 4f, cx = a * (0.34f + 0.085f * i), cy = 0.60f - 0.055f * i + 0.05f * MathF.Sin(i * 1.9f), r = 0.40f - 0.045f * i;
			float d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)), ds = MathF.Sqrt((x - cx) * (x - cx) + (y - cy - 0.03f) * (y - cy - 0.03f));
			c *= 1f - 0.45f * Smooth(r + 0.10f, r - 0.02f, ds) * Smooth(r - p, r + p, d);
			float inside = Smooth(r + p, r - p, d);
			if (inside <= 0f)
			{
				continue;
			}
			float along = Math.Clamp(((x - cx) * 0.72f + (y - cy) * 0.69f) / r * 0.5f + 0.5f, 0f, 1f);
			Vector3 tint = Mix(GlassC[2 + i % 5], GlassC[2 + (i + 1) % 5], along);
			Vector3 body = Mix(c * 0.55f, tint, 0.46f + 0.22f * (1f - along));
			float edge = Smooth(r - 0.018f, r, d);
			body += Vector3.One * (edge * edge * 0.20f * Smooth(0.75f, 0.05f, along)) + tint * edge * 0.14f;
			c = Mix(c, body, inside);
		}
		return c;
	}

	private static readonly Vector3[] SeaC = { C(0x0E1220), C(0x2C3350), C(0x8C6A72), C(0xFFE6C4), C(0x0B0E18), C(0x39405C) };

	private static Vector3 Sea(float x, float y, float a, float p)
	{
		const float line = 0.60f;
		float mx = a * 0.5f, my = 0.33f;
		Vector3 Sky(float u, float v, bool moon)
		{
			Vector3 s = Mix(Mix(SeaC[0], SeaC[1], Smooth(-0.1f, 0.46f, v)), SeaC[2], Smooth(0.30f, 0.64f, v));
			s += SeaC[3] * (Glow(u, v, mx, my, 0.30f) * 0.13f + Glow(u, v, mx, my, 0.11f) * 0.17f);
			float d = MathF.Sqrt((u - mx) * (u - mx) + (v - my) * (v - my));
			return moon ? Mix(s, SeaC[3], Smooth(0.062f + p, 0.062f - p, d)) : s;
		}
		if (y < line)
		{
			return Sky(x, y, moon: true);
		}
		// the water: the sky upside down, stretched, broken into flat waves that grow towards the front
		float depth = (y - line) / (1f - line), far = 1f / (depth * 7f + 0.16f);
		float wave = (Noise(x * (2f + 5.5f * far), depth * far * 90f) - 0.5f) + 0.5f * (Noise(x * (5f + 9f * far) + 40f, depth * far * 210f) - 0.5f);
		Vector3 c = Sky(x, line - Math.Clamp(depth * 0.52f + wave * 0.10f, 0f, line), moon: false) * (0.72f - 0.38f * depth);
		c = Mix(c, SeaC[4], 0.34f + 0.30f * depth);
		float wide = 0.045f + depth * 0.13f, lane = MathF.Exp(-MathF.Pow((x - mx) / wide, 2f));
		c += SeaC[3] * (lane * Smooth(0.10f, 0.42f, wave + 0.16f) * (0.62f - 0.38f * depth));
		return c + SeaC[5] * MathF.Exp(-(y - line) * 160f) * 0.25f;
	}

	private static readonly Vector3[] OrbitC = { C(0x0F0D10), C(0x231B20), C(0xF0B777), C(0xFFE8C8), C(0x8D5A45) };

	private static Vector3 Orbit(float x, float y, float a, float p)
	{
		float cx = a * 0.5f, cy = 0.5f, dx = x - cx, dy = y - cy, d = MathF.Sqrt(dx * dx + dy * dy);
		Vector3 c = Mix(OrbitC[1], OrbitC[0], Smooth(0.05f, 0.95f, d));
		c += OrbitC[2] * (MathF.Exp(-d * d / 0.022f) * 0.26f + MathF.Exp(-d * d / 0.16f) * 0.05f);
		float w = Math.Max(0.00085f, p * 0.75f);
		for (int i = 0; i < 6; i++)
		{
			float r = 0.155f + 0.082f * i + 0.007f * i * i, turn = 2.1f + i * 1.13f, px = cx + r * MathF.Cos(turn), py = cy + r * MathF.Sin(turn);
			float back = MathF.Atan2(dy, dx) - turn;
			back -= MathF.Floor(back / MathF.Tau) * MathF.Tau;
			// a path that fades behind its body
			float path = Smooth(w + p, w - p * 0.3f, MathF.Abs(d - r)) * (0.10f + 0.62f * MathF.Pow(back / MathF.Tau, 2.6f));
			c += OrbitC[2] * path * (1f - i * 0.09f);
			float body = 0.0052f + 0.0026f * (i * 3 % 4), q = MathF.Sqrt((x - px) * (x - px) + (y - py) * (y - py));
			c += OrbitC[2] * MathF.Exp(-q * q / (body * body * 9f)) * 0.22f;
			c = Mix(c, Mix(OrbitC[3], OrbitC[4], Smooth(-body, body, (x - px) * dx / Math.Max(d, 0.001f) + (y - py) * dy / Math.Max(d, 0.001f))), Smooth(body + p, body - p, q));
		}
		Vector3 sun = Mix(OrbitC[3], OrbitC[2], Smooth(0f, 0.062f, d));
		return Mix(c, sun, Smooth(0.062f + p, 0.062f - p, d));
	}

	private static readonly Vector3[] GraphiteC = { C(0x141416), C(0x2D2C30), C(0x5A5656) };

	private static Vector3 Graphite(float x, float y, float a, float p)
	{
		Vector3 c = Mix(GraphiteC[1], GraphiteC[0], Smooth(0f, 1.3f, x / a * 0.6f + y * 0.7f));
		for (int i = 0; i < 7; i++)
		{
			float d = x * 0.5f + y * 0.86f - (0.30f + 0.20f * i + 0.03f * MathF.Sin(i * 2f));
			if (d < -p)
			{
				continue;
			}
			float over = Smooth(-p, p, d);
			Vector3 body = Mix(GraphiteC[2], GraphiteC[0], Smooth(0f, 0.24f, d)) * (0.66f - 0.055f * i);
			c = Mix(c, body, over * 0.82f) + GraphiteC[2] * (over * MathF.Exp(-d * 300f) * 0.20f);
		}
		return c;
	}

	private static readonly Vector3[] PaperC = { C(0xF6EFE6), C(0xEFD9C3), C(0xE3B48F), C(0xC98A6B), C(0x94636A), C(0x5E4A63) };

	// Cut sheets, each throwing its shade on the one behind.
	private static Vector3 Paper(float x, float y, float a, float p)
	{
		Vector3 c = PaperC[0];
		for (int i = 1; i < 6; i++)
		{
			float u = x / a, h = 0.16f + 0.155f * i + 0.075f * MathF.Sin(u * 4.1f + i * 1.9f) + 0.035f * MathF.Sin(u * 8.3f - i * 1.1f) + 0.10f * (0.5f - u) * (i % 2 == 0 ? 1f : -1f);
			float d = y - h;
			if (d < 0f)
			{
				c *= 1f - 0.34f * MathF.Exp(d * 26f);
			}
			c = Mix(c, PaperC[i] * (1f - 0.06f * Smooth(0f, 0.3f, d)) + Vector3.One * 0.05f * MathF.Exp(-MathF.Abs(d) * 500f), Smooth(-p, p, d));
		}
		return c;
	}

	private static readonly Vector3[] SandC = { C(0xEFE7DD), C(0xD3C2B0), C(0xFFFCF8) };

	// Raked sand around two stones.
	private static Vector3 Sand(float x, float y, float a, float p)
	{
		float d1 = MathF.Sqrt(MathF.Pow(x - a * 0.68f, 2f) + MathF.Pow(y - 0.44f, 2f)) - 0.105f, d2 = MathF.Sqrt(MathF.Pow(x - a * 0.555f, 2f) + MathF.Pow(y - 0.66f, 2f)) - 0.052f;
		float k = 0.16f, near = -k * MathF.Log(MathF.Exp(-d1 / k) + MathF.Exp(-d2 / k) + MathF.Exp(-(0.58f + 0.16f * MathF.Sin(x * 1.1f) - y * 0.16f) / k));
		float phase = near * 88f, groove = MathF.Cos(phase), fine = Math.Clamp(1f - p * 88f / 2.2f, 0f, 1f);
		Vector3 c = Mix(SandC[1], SandC[0], 0.60f + 0.34f * groove * fine + 0.10f * (0.5f - y));
		c += (SandC[2] - c) * (0.35f * fine * MathF.Pow(Math.Max(0f, MathF.Sin(phase)), 3f));
		foreach ((float d, float sx, float sy, float r) in new[] { (d1, a * 0.68f, 0.44f, 0.105f), (d2, a * 0.555f, 0.66f, 0.052f) })
		{
			float shade = MathF.Sqrt(MathF.Pow(x - sx - r * 0.20f, 2f) + MathF.Pow(y - sy - r * 0.26f, 2f)) - r;
			c *= 1f - 0.52f * Smooth(r * 0.42f, -r * 0.10f, shade) * Smooth(-p, p, d);
			if (d < p)
			{
				float nx = (x - sx) / r, ny = (y - sy) / r, nz = MathF.Sqrt(Math.Max(0f, 1f - nx * nx - ny * ny)), lit = Math.Max(0f, -0.48f * nx - 0.60f * ny + 0.64f * nz);
				Vector3 stone = Mix(C(0x3B3536), C(0xA89C92), lit) + Vector3.One * MathF.Pow(lit, 24f) * 0.10f;
				c = Mix(c, stone, Smooth(p, -p, d));
			}
		}
		return c;
	}

	// ----- on the desktop

	internal static string? HomeForTest;

	private static string Home => HomeForTest ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer");

	internal static string Folder => Path.Combine(Home, "pictures");

	private static string BeforeFile => Path.Combine(Folder, "before.json");

	internal static bool IsMade(string? path) => !string.IsNullOrEmpty(path) && path.StartsWith(Folder + "\\", StringComparison.OrdinalIgnoreCase);

	// (the picture of Dark rest too: a screen that was away when it ended comes back with it)
	internal static bool IsOurs(string? path) => IsMade(path) || WebPictures.IsOurs(path) || string.Equals(path, EightPicture, StringComparison.OrdinalIgnoreCase) || SeasonalArt.IsSeasonalFile(path);

	// The picture of Windows 8.1, where there is one, goes the same way as ours: one note for all of them.
	internal static string EightPicture => Path.Combine(Home, "assets", "win81", "wallpaper", "img0.jpg");

	// (versions before 2027 kept a note of its own for it)
	private static string EightNote => Path.Combine(Home, "snapshots", "wallpaper.json");

	// Dark rest keeps its copies of the user's own picture here and clears them away by itself.
	internal static string SeasonalCopies => Path.Combine(Home, "seasonal-backup");

	internal static bool CanPutBack => File.Exists(BeforeFile) || File.Exists(EightNote);

	internal static readonly object Turn = new object();

	// One change of the picture at a time: a way back while another picture is being made would leave that one without a note.
	private static string One(Func<string> what)
	{
		if (!System.Threading.Monitor.TryEnter(Turn))
		{
			return "Another change of the picture is still running. Try again in a moment.";
		}
		try
		{
			PictureUse.Overtaken();
			return what();
		}
		finally
		{
			System.Threading.Monitor.Exit(Turn);
		}
	}

	// Only on the user's own click. Made for the largest screen; what was there is kept the first time.
	internal static string Set(Art art) => One(() => Make(art));

	private static string Make(Art art)
	{
		if (Keep() is { Length: > 0 } no)
		{
			return no;
		}
		System.Drawing.Rectangle big = System.Windows.Forms.Screen.AllScreens.Select(s => s.Bounds).OrderByDescending(r => (long)r.Width * r.Height).First();
		string file = Path.Combine(Folder, $"{art.Id}-{big.Width}x{big.Height}.png");
		if (!File.Exists(file))
		{
			long t0 = Stopwatch.GetTimestamp();
			PngBitmapEncoder png = new PngBitmapEncoder();
			png.Frames.Add(BitmapFrame.Create(Picture(art, big.Width, big.Height)));
			string half = file + ".new";
			using (FileStream to = File.Create(half))
			{
				png.Save(to);
			}
			File.Move(half, file, overwrite: true);
			Logger.Log($"Desktop picture {art.Id}: made in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms, {new FileInfo(file).Length / 1048576.0:0.0} MB");
		}
		return DesktopWallpaperApi.SetAll(file) ? "" : "Windows did not take the picture.";
	}

	// A picture of the collection, on every screen or on the one with these bounds.
	internal static string SetFile(string file, System.Drawing.Rectangle? screen = null) => One(() => Put(file, screen));

	private static string Put(string file, System.Drawing.Rectangle? screen)
	{
		string? id = screen is System.Drawing.Rectangle r ? DesktopWallpaperApi.IdAt(r) : null;
		if (screen != null && id == null)
		{
			return "Windows did not take the picture.";
		}
		if (Keep(id) is { Length: > 0 } no)
		{
			return no;
		}
		bool done = id != null ? DesktopWallpaperApi.SetOn(new[] { id }, file) : DesktopWallpaperApi.SetAll(file);
		Logger.Log($"Desktop picture {Path.GetFileName(file)}: {(done ? "set" : "not taken")}{(screen is System.Drawing.Rectangle on ? $" on the screen at {on.X},{on.Y}" : "")}");
		return done ? "" : "Windows did not take the picture.";
	}

	// What is there is kept before the first of ours is set, on every screen or only on "id"; the words say why none can be.
	private static string Keep(string? id = null)
	{
		if (HomeForTest == null)
		{
			SettingsGuard.ThrowIfReadOnly("the desktop picture");
		}
		if (Resting() is { Length: > 0 } rest)
		{
			return rest;
		}
		Directory.CreateDirectory(Folder);
		DesktopWallpaperSnapshot now = DesktopWallpaperApi.Capture(out string? skip);
		if (skip != null)
		{
			return "Your desktop shows a " + skip + ", which could not be put back. Choose a picture in Windows' settings first.";
		}
		DesktopWallpaperSnapshot? before = Noted(out string wrong, out bool later);
		if (later)
		{
			return wrong;
		}
		foreach (MonitorWallpaper m in now.Monitors.Where(m => !IsOurs(m.Path)))
		{
			m.From = m.Path;
			MonitorWallpaper? had = before?.Monitors.FirstOrDefault(x => string.Equals(x.MonitorId, m.MonitorId, StringComparison.OrdinalIgnoreCase) && (string.Equals(x.Path, m.From, StringComparison.OrdinalIgnoreCase) || string.Equals(x.From, m.From, StringComparison.OrdinalIgnoreCase)));
			m.Path = DesktopWallpaperApi.Lasting(m.Path, UserFolder);
			m.Spare = DesktopWallpaperApi.Spare(m.Path, UserFolder) ?? (File.Exists(had?.Spare) ? had!.Spare : null);   // (no new copy now: the one from before is still good)
			if ((id == null || string.Equals(id, m.MonitorId, StringComparison.OrdinalIgnoreCase)) && !DesktopWallpaperApi.WillLast(m))
			{
				return "Your picture could not be kept, so nothing was changed. Choose a picture in Windows' settings first.";
			}
		}
		if (Merge(before, now, IsOurs) is DesktopWallpaperSnapshot note)
		{
			Note(note);
			Sweep(note, now);
		}
		return "";
	}

	// While Dark rest holds the desktop picture, or a change of look is on its way, its own note is the one that counts.
	private static string Resting() => SeasonalTheme.IsBusy ? "The look is changing just now. Try again in a moment."
		: SeasonalTheme.OwnsDesktopWallpaper ? "Dark rest has a picture of its own. Choose Light or Dark first." : "";

	// Dark rest has ended, and these screens were away and did not take their own picture: it waits in our note, so that "Put my picture
	// back" finds it when they come back.
	internal static void Await(DesktopWallpaperSnapshot of, List<string> screens)
	{
		List<MonitorWallpaper> late = of.Monitors.Where(m => screens.Contains(m.MonitorId, StringComparer.OrdinalIgnoreCase) && !IsOurs(m.Path)).Select(m => m.Copy()).ToList();
		if (late.Count == 0)
		{
			return;   // (with one of ours below Dark rest our note has its picture already)
		}
		DesktopWallpaperSnapshot? note = Noted(out _, out bool later);
		if (later)
		{
			Logger.Log("Desktop picture: the note could not be read, so the picture of a screen that is away is not in it");
			return;
		}
		if (note == null)
		{
			note = of.Clone();
			note.AppliedPath = "";
			note.Monitors.Clear();
		}
		note.Monitors.RemoveAll(m => late.Any(x => string.Equals(x.MonitorId, m.MonitorId, StringComparison.OrdinalIgnoreCase)));
		foreach (MonitorWallpaper m in late)
		{
			m.From ??= m.Path;
			m.Path = DesktopWallpaperApi.Lasting(m.Path, UserFolder);   // (Dark rest clears its own copies away)
			m.Spare = File.Exists(m.Spare) ? m.Spare : DesktopWallpaperApi.Spare(m.Path, UserFolder);
			note.Monitors.Add(m);
		}
		Note(note);
		Logger.Log($"Desktop picture: {late.Count} screen(s) that are away wait for their picture");
	}

	// Copies of the user's own pictures whose file Windows writes over or that is gone; apart from ours, so none is taken for one.
	internal static string UserFolder => Path.Combine(Home, "pictures-own");

	// What was noted. "later": a note is there but cannot be read at this moment, so nothing may be written over it.
	private static DesktopWallpaperSnapshot? Noted(out string wrong, out bool later)
	{
		(wrong, later) = ("", false);
		DesktopWallpaperSnapshot? note = null;
		for (int i = 0; note == null && File.Exists(BeforeFile); i++)
		{
			try
			{
				note = JsonSerializer.Deserialize<DesktopWallpaperSnapshot>(File.ReadAllText(BeforeFile)) ?? throw new JsonException("it is empty");
			}
			catch (Exception ex) when (ex is JsonException or NotSupportedException)
			{
				Aside(BeforeFile, ex);
				wrong = "The note of your picture was damaged. Choose your picture in Windows' settings.";
				break;
			}
			catch (Exception ex)
			{
				if (i < 4)
				{
					System.Threading.Thread.Sleep(50);   // (another program reads it just now)
					continue;
				}
				Logger.Log("Desktop picture: the note of what was there cannot be read: " + ex.Message);
				(wrong, later) = ("The note of your picture cannot be read now. Try again in a moment.", true);
				return null;
			}
		}
		if (File.Exists(EightNote))
		{
			try
			{
				Adopt(ref note);
			}
			catch (Exception ex) when (ex is JsonException or InvalidOperationException)
			{
				Aside(EightNote, ex);
			}
			catch (Exception ex)
			{
				Logger.Log("Desktop picture: the older note stays for now: " + ex.Message);
			}
		}
		return note;
	}

	// A damaged note makes room: it would stand in the way of every later picture.
	private static void Aside(string file, Exception why)
	{
		Logger.Log("Desktop picture: " + Path.GetFileName(file) + " is damaged and is put aside: " + why.Message);
		try
		{
			File.Move(file, file + ".bad", overwrite: true);
		}
		catch (Exception ex)
		{
			Logger.Log("Desktop picture: it stays where it is: " + ex.Message);
		}
	}

	// The older note knows one picture for the whole desktop: the one that was there before that of Windows 8.1. It stands for the screens
	// for which the one of Windows 8.1 was noted as the user's own, and for those that show one of ours and have no entry.
	private static void Adopt(ref DesktopWallpaperSnapshot? note)
	{
		using JsonDocument old = JsonDocument.Parse(File.ReadAllText(EightNote));
		string Of(string name) => old.RootElement.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
		string path = Of("WallPaper");
		if (!IsOurs(path))
		{
			DesktopWallpaperSnapshot now = DesktopWallpaperApi.Capture(out _);
			List<MonitorWallpaper> noted = note?.Monitors ?? new List<MonitorWallpaper>();
			List<MonitorWallpaper> over = noted.Where(m => string.Equals(m.Path, EightPicture, StringComparison.OrdinalIgnoreCase)).ToList();
			List<MonitorWallpaper> without = now.Monitors.Where(m => IsOurs(m.Path) && !noted.Any(x => string.Equals(x.MonitorId, m.MonitorId, StringComparison.OrdinalIgnoreCase))).ToList();
			if (over.Count + without.Count > 0)
			{
				string lasting = DesktopWallpaperApi.Lasting(path, UserFolder);
				string? spare = DesktopWallpaperApi.Spare(lasting, UserFolder);
				if (note == null)
				{
					note = now.Clone();
					note.Monitors.Clear();
					note.Position = DesktopWallpaperApi.StyleToPosition(Of("Style"), Of("Tile"));
					(note.RegWallPaper, note.RegWallpaperStyle, note.RegTileWallpaper) = (path, Of("Style"), Of("Tile"));
				}
				over.ForEach(m => (m.Path, m.Spare) = (lasting, spare));
				note.Monitors.AddRange(without.Select(m => new MonitorWallpaper { MonitorId = m.MonitorId, Path = lasting, Spare = spare }));
				Note(note);
			}
		}
		File.Delete(EightNote);
	}

	// Every picture file somebody still counts on, besides what the screens show now: the notes, the way back of Dark rest and of "Set as
	// wallpaper", and the other desktops of Windows. "sure" is false when one of them cannot be read: then nothing is cleared away.
	internal static HashSet<string> Needed(out bool sure)
	{
		HashSet<string> all = new HashSet<string>(NotedFiles(out sure), StringComparer.OrdinalIgnoreCase);
		DesktopWallpaperSnapshot? rest = SeasonalTheme.CachedOriginal?.Wallpaper;
		if (rest == null && SeasonalTheme.OwnsDesktopWallpaper)
		{
			sure = false;
		}
		all.UnionWith(Files(rest));
		all.UnionWith(PictureUse.Counted);
		try
		{
			all.UnionWith(OnDesktops());
		}
		catch (Exception ex)
		{
			Logger.Log("Desktop picture: the other desktops could not be read: " + ex.Message);
			sure = false;
		}
		all.Remove("");
		return all;
	}

	internal static IEnumerable<string> Files(DesktopWallpaperSnapshot? of) => of?.Monitors.SelectMany(static m => new[] { m.Path ?? "", m.Spare ?? "", m.From ?? "" }) ?? Enumerable.Empty<string>();

	// The pictures of the desktops between which one goes with Win+Ctrl and the arrows: only the one in front is in what Windows tells.
	internal static List<string> OnDesktops()
	{
		List<string> all = DesktopsForTest?.ToList() ?? new List<string>();
		using RegistryKey? k = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\VirtualDesktops\\Desktops");
		foreach (string name in k?.GetSubKeyNames() ?? Array.Empty<string>())
		{
			using RegistryKey? one = k!.OpenSubKey(name);
			if (one?.GetValue("Wallpaper") is string { Length: > 0 } path)
			{
				all.Add(path);
			}
		}
		return all;
	}

	internal static string[]? DesktopsForTest;

	// The files the notes name, for whoever clears copies away. "sure" is false when a note is there that cannot be read.
	internal static List<string> NotedFiles(out bool sure)
	{
		List<string> all = new List<string>();
		sure = true;
		try
		{
			if (File.Exists(BeforeFile))
			{
				all.AddRange(JsonSerializer.Deserialize<DesktopWallpaperSnapshot>(File.ReadAllText(BeforeFile))!.Monitors.SelectMany(m => new[] { m.Path, m.Spare ?? "" }));
			}
			if (File.Exists(EightNote))
			{
				using JsonDocument old = JsonDocument.Parse(File.ReadAllText(EightNote));
				if (old.RootElement.TryGetProperty("WallPaper", out JsonElement v) && v.ValueKind == JsonValueKind.String)
				{
					all.Add(v.GetString()!);
				}
			}
		}
		catch
		{
			sure = false;
		}
		all.RemoveAll(string.IsNullOrEmpty);
		return all;
	}

	private static void Note(DesktopWallpaperSnapshot note)
	{
		Directory.CreateDirectory(Folder);
		File.WriteAllText(BeforeFile + ".new", JsonSerializer.Serialize(note));
		File.Move(BeforeFile + ".new", BeforeFile, overwrite: true);
	}

	// What is to be put back, screen by screen: one that shows a picture of the user's own is noted as it is now, one that shows
	// ours or is not connected keeps what was noted for it. Null: there is nothing of the user's own to note.
	internal static DesktopWallpaperSnapshot? Merge(DesktopWallpaperSnapshot? before, DesktopWallpaperSnapshot now, Func<string?, bool> isOurs)
	{
		static bool Same(MonitorWallpaper a, MonitorWallpaper b) => string.Equals(a.MonitorId, b.MonitorId, StringComparison.OrdinalIgnoreCase);
		List<MonitorWallpaper> own = now.Monitors.Where(m => !isOurs(m.Path)).ToList();
		bool some = own.Count < now.Monitors.Count;
		if (some && before == null && own.Count == 0)
		{
			return null;
		}
		// (the place of the picture and the colour are of the whole desktop: with one of ours on it they are the noted ones)
		DesktopWallpaperSnapshot note = (some && before != null ? before : now).Clone();
		note.Monitors = own.Select(m => m.Copy()).ToList();
		// (another picture of the user's own was chosen since: what was noted for a screen that is not here may be out of date)
		static bool Was(MonitorWallpaper had, string path) => string.Equals(had.Path, path, StringComparison.OrdinalIgnoreCase) || string.Equals(had.Spare, path, StringComparison.OrdinalIgnoreCase) || string.Equals(had.From, path, StringComparison.OrdinalIgnoreCase)
			|| had.Path.Length == 0 && Path.GetFileName(path).StartsWith("colour-", StringComparison.OrdinalIgnoreCase);
		bool since = before != null && own.Any(m => before.Monitors.Find(x => Same(x, m)) is MonitorWallpaper had && !Was(had, m.From ?? m.Path));
		foreach (MonitorWallpaper m in before?.Monitors ?? new List<MonitorWallpaper>())
		{
			if (!note.Monitors.Any(x => Same(x, m)) && !isOurs(m.Path))
			{
				MonitorWallpaper kept = m.Copy();
				kept.Older |= since && !now.Monitors.Any(x => Same(x, m));
				note.Monitors.Add(kept);
			}
		}
		return note;
	}

	// Copies nobody needs any more.
	private static void Sweep(DesktopWallpaperSnapshot note, DesktopWallpaperSnapshot now)
	{
		try
		{
			if (!Directory.Exists(UserFolder))
			{
				return;
			}
			HashSet<string> needed = Needed(out bool sure);
			if (!sure)
			{
				return;
			}
			needed.UnionWith(Files(note).Concat(Files(now)));
			foreach (string file in Directory.GetFiles(UserFolder).Where(f => !needed.Contains(f)))
			{
				File.Delete(file);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Desktop picture: old copies stay: " + ex.Message);
		}
	}

	internal static string PutBack() => One(GiveBack);

	private static string GiveBack()
	{
		if (HomeForTest == null)
		{
			SettingsGuard.ThrowIfReadOnly("the desktop picture");
		}
		if (Resting() is { Length: > 0 } rest)
		{
			return rest;
		}
		if (Noted(out string wrong, out _) is not DesktopWallpaperSnapshot before)
		{
			return wrong;   // (empty: nothing was noted, or what the older version had noted is of no use any more)
		}
		string how = DesktopWallpaperApi.RestoreIfOurs(before, IsOurs, out List<string> waiting);
		if (how.StartsWith("failed", StringComparison.Ordinal))
		{
			return "Windows did not take the picture.";
		}
		// The note goes when each screen in it has its own again. One that is not connected now still waits for its picture, and a
		// desktop with nothing of ours on it (the picture of another style, say) had nothing to take.
		// (a screen that is not connected is in Windows' list only when a picture was assigned to it: then it has its own again)
		HashSet<string> here = new HashSet<string>(DesktopWallpaperApi.Capture(out _).Monitors.Select(m => m.MonitorId), StringComparer.OrdinalIgnoreCase);
		if (how != "kept-user" && waiting.Count == 0 && before.Monitors.All(m => m.Older || here.Contains(m.MonitorId)))
		{
			File.Delete(BeforeFile);
		}
		return "";
	}
}
