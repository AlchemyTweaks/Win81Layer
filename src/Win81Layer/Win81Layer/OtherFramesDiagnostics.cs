#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Win81Layer;

// --appstest <folder> frames: the title bars of other programs' windows, tried on windows of the test itself and only on those.
internal static class OtherFramesDiagnostics
{
	internal static void Run(AppsDiagnostics.Test t)
	{
		bool dark = ShellTheme.IsDark;
		try
		{
			foreach (bool d in new[] { true, false })
			{
				ShellTheme.ForceForTest(d);
				foreach (StyleKind kind in Enum.GetValues<StyleKind>())
				{
					foreach (bool glass in new[] { true, false })
					{
						OtherFrames.Paint? p = OtherFrames.Of(kind, glass);
						string what = $"{kind} {(d ? "dark" : "light")}{(glass ? " glass" : "")}";
						if (kind == StyleKind.Windows11)
						{
							t.Check(what + ": Windows' own", p == null);
							continue;
						}
						t.Check(what + ": a paint", p != null, p?.ToString() ?? "");
						if (p == null)
						{
							continue;
						}
						Color bar = p.Title < 0 ? p.Dark ? Color.FromRgb(0x2B, 0x2B, 0x2B) : Color.FromRgb(0xEE, 0xEE, 0xEE) : Of(p.Title);
						double c = Contrast(bar, Of(p.Word));
						t.Check(what + ": the title is readable", c >= 4.5, $"contrast {c:0.0}");
						t.Check(what + ": dark goes with the letters", p.Dark == (Light(Of(p.Word)) > Light(bar)) || kind != StyleKind.Mac);
					}
				}
			}
		}
		finally
		{
			ShellTheme.ForceForTest(dark);
		}
		OtherFrames.Paint mac = OtherFrames.Of(StyleKind.Mac, glass: true)!, old = OtherFrames.Of(StyleKind.Windows81, glass: false)!;
		Window plain = t.Show(new Window { Title = "plain", Content = new Grid() }, 420.0, 260.0);
		Window bare = t.Show(new Window { Title = "bare", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Content = new Grid() }, 420.0, 260.0);
		nint h = new WindowInteropHelper(plain).Handle, b = new WindowInteropHelper(bare).Handle;
		OtherFrames.QaOwn = true;
		try
		{
			int wasDark = OtherFrames.QaRead(h, 20), wasGlass = OtherFrames.QaRead(h, 38);
			t.Check("a title bar of Windows is known", OtherFrames.Titled(h));
			t.Check("a window without one is left alone", !OtherFrames.Dress(b, mac) && !OtherFrames.QaMarked(b));
			t.Check("dressed", OtherFrames.Dress(h, mac) && OtherFrames.QaMarked(h));
			t.Check("glass and dark are on the window", OtherFrames.QaRead(h, 20) == (mac.Dark ? 1 : 0) && (!CompositionCapabilities.SupportsSystemBackdrop || OtherFrames.QaRead(h, 38) == (mac.Glass ? 3 : Math.Max(0, wasGlass))), $"{OtherFrames.QaRead(h, 20)} {OtherFrames.QaRead(h, 38)}");
			OtherFrames.Dress(h, old);
			t.Check("another style: no glass is left", !CompositionCapabilities.SupportsSystemBackdrop || OtherFrames.QaRead(h, 38) == Math.Max(0, wasGlass), OtherFrames.QaRead(h, 38).ToString());
			plain.WindowState = WindowState.Minimized;
			t.Rest(60);
			t.Check("minimized: it still counts as what it was", OtherFrames.Titled(h));
			t.Check("put back", OtherFrames.Undress(h) && !OtherFrames.QaMarked(h) && !OtherFrames.Undress(h));
			t.Check("as it was before", OtherFrames.QaRead(h, 20) == wasDark && OtherFrames.QaRead(h, 38) == wasGlass, $"{wasDark} {wasGlass}");
			plain.WindowState = WindowState.Normal;
			t.Rest(60);
			OtherFrames.Dress(h, mac);
			OtherFrames.QaLeave(new[] { System.IO.Path.GetFileName(Environment.ProcessPath)! });
			t.Check("put on the list of those left alone: as Windows has it", !OtherFrames.Dress(h, mac) && !OtherFrames.QaMarked(h));
			OtherFrames.QaLeave(Array.Empty<string>());
			if (CompositionCapabilities.SupportsSystemBackdrop)
			{
				OtherFrames.QaSet(h, 38, 2);
				OtherFrames.QaSet(h, 33, 3);
				OtherFrames.Dress(h, old);
				OtherFrames.Dress(h, old);
				t.Check("a window with a material of its own: only its corners, also at the second look", OtherFrames.QaRead(h, 38) == 2 && OtherFrames.QaRead(h, 33) == 1 && OtherFrames.QaRead(h, 20) == wasDark);
				t.Check("and the Mac style leaves it alone", !OtherFrames.Dress(h, mac) && !OtherFrames.QaMarked(h) && OtherFrames.QaRead(h, 33) == 3 && OtherFrames.QaRead(h, 38) == 2);
				OtherFrames.QaSet(h, 38, Math.Max(0, wasGlass));
				OtherFrames.QaSet(h, 33, 0);
			}
			bool now = ShellTheme.IsDark;
			OtherFrames.QaSet(h, 20, now ? 1 : 0);
			OtherFrames.Dress(h, mac);
			ShellTheme.ForceForTest(!now);
			OtherFrames.Undress(h);
			t.Check("light or dark has changed since: it goes with Windows of now", OtherFrames.QaRead(h, 20) == (now ? 0 : 1));
			ShellTheme.ForceForTest(now);
			OtherFrames.QaSet(h, 20, wasDark);
			double[] first = Times(() => OtherFrames.Dress(h, mac), () => OtherFrames.Undress(h)), again = Times(() => OtherFrames.Dress(h, mac), null);
			t.Check("a new window costs next to nothing", first[first.Length / 2] < 2.0, $"{first[first.Length / 2]:0.000} ms, most {first[^1]:0.000} ms");
			t.Check("one seen before costs less", again[again.Length / 2] < 0.2, $"{again[again.Length / 2]:0.000} ms");
			OtherFrames.Undress(h);
		}
		finally
		{
			OtherFrames.QaOwn = false;
			plain.Close();
			bare.Close();
		}
		t.Check("the programs that are open can be listed", OtherFrames.Programs() != null);
	}

	private static double[] Times(Action what, Action? between)
	{
		List<double> all = new List<double>();
		for (int i = 0; i < 60; i++)
		{
			long at = Stopwatch.GetTimestamp();
			what();
			all.Add(Stopwatch.GetElapsedTime(at).TotalMilliseconds);
			between?.Invoke();
		}
		return all.OrderBy(x => x).ToArray();
	}

	private static Color Of(int v) => Color.FromRgb((byte)v, (byte)(v >> 8), (byte)(v >> 16));

	private static double Light(Color c)
	{
		static double L(byte v) => v / 255.0 is var x && x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
		return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
	}

	private static double Contrast(Color a, Color b) => (Math.Max(Light(a), Light(b)) + 0.05) / (Math.Min(Light(a), Light(b)) + 0.05);
}
