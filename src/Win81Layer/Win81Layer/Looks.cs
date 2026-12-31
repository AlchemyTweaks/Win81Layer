#nullable enable

using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

// The look in one word: light, dark, or Dark rest (the launcher's own warm black). Light and dark are Windows' own setting, so
// programs follow them too; Dark rest keeps what was there before it and brings it back.
internal static class Looks
{
	internal const string Light = "light", Dark = "dark", Rest = SeasonalTheme.Rest;

	internal static readonly (string Id, string Label, string Tip)[] Choices =
	{
		(Light, "Light", "Light windows, menus and panels, in the programs too"),
		(Dark, "Dark", "Dark windows, menus and panels, in the programs too"),
		(Rest, SeasonalTheme.Find(SeasonalTheme.Rest)?.Name ?? "Dark rest", "Black and warm, for long evenings")
	};

	internal static string Now => SeasonalTheme.IsRest(SeasonalTheme.NormalizeId(SettingsStore.FastSnapshot.SeasonalActive)) ? Rest : ShellTheme.IsDark ? Dark : Light;

	internal static string Name(string? id)
	{
		foreach ((string own, string label, _) in Choices)
		{
			if (string.Equals(own, id, StringComparison.OrdinalIgnoreCase))
			{
				return label;
			}
		}
		return "Your own";   // (an entry of an older journal)
	}

	// UI thread. keepTheme: only an option of Dark rest changed, Windows' light or dark stays.
	internal static async Task<SeasonalResult> ApplyAsync(string id, bool keepTheme = false)
	{
		if (id == Rest)
		{
			return await SeasonalTheme.ApplyAsync(Rest, keepTheme);
		}
		SeasonalResult r = new SeasonalResult { Success = true, Message = Name(id) + " is on." };
		if (SeasonalTheme.NormalizeId(SettingsStore.FastSnapshot.SeasonalActive).Length > 0)
		{
			r = await SeasonalTheme.ApplyAsync(SeasonalTheme.Normal);
		}
		if (r.Success && (id == Light || id == Dark))
		{
			ShellTheme.Refresh();
			ShellTheme.Set(id == Dark);
		}
		return r;
	}
}

// A small desktop in one of the looks: a window with its side, a few lines and one thing chosen, in the manner of the style.
internal sealed class LookPicture : FrameworkElement
{
	private readonly string _id;

	private readonly Color _accent;

	internal LookPicture(string id, Color accent)
	{
		(_id, _accent) = (id, accent);
		Width = 124.0;
		Height = 76.0;
		SnapsToDevicePixels = true;
		if (Look.Premium)
		{
			Look.SetClipRadius(this, 7.0);
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight;
		(Color back, Color page, Color side, Color line, Color accent) = _id switch
		{
			Looks.Light => (Hex(0xC9D3DD), Hex(0xFFFFFF), Hex(0xEDEDEF), Hex(0xC4C4C8), _accent),
			Looks.Dark => (Hex(0x3B4149), Hex(0x232325), Hex(0x303033), Hex(0x66666B), _accent),
			_ => (Mix(DarkRestPalette.CanvasColor, DarkRestPalette.InkColor, 0.10), DarkRestPalette.CanvasColor, DarkRestPalette.CardColor, Mix(DarkRestPalette.CanvasColor, DarkRestPalette.InkColor, 0.34), DarkRestPalette.AccentFillColor)
		};
		dc.DrawRectangle(Solid(back), null, new Rect(0.0, 0.0, w, h));
		StyleKind kind = ShellStyle.Now;
		double r = Look.Premium ? 5.0 : 0.0;
		Rect win = new Rect(16.0, 11.0, w - 32.0, h - 19.0);
		dc.DrawRoundedRectangle(Solid(Color.FromArgb(0x30, 0, 0, 0)), null, new Rect(win.X - 1.0, win.Y, win.Width + 2.0, win.Height + 2.0), r + 1.0, r + 1.0);
		dc.PushClip(new RectangleGeometry(win, r, r));
		dc.DrawRectangle(Solid(page), null, win);
		dc.DrawRectangle(Solid(kind == StyleKind.Windows81 ? accent : side), null, new Rect(win.X, win.Y, 30.0, win.Height));
		dc.Pop();
		if (kind == StyleKind.Mac)
		{
			int[] lights = { 0xFF5F57, 0xFEBC2E, 0x28C840 };
			for (int i = 0; i < 3; i++)
			{
				dc.DrawEllipse(Solid(Hex(lights[i])), null, new Point(win.X + 6.5 + i * 6.0, win.Y + 6.5), 2.0, 2.0);
			}
		}
		else
		{
			dc.DrawRectangle(Solid(kind == StyleKind.Windows11 ? line : Hex(0xC75050)), null, new Rect(win.Right - 9.0, win.Y + (kind == StyleKind.Windows11 ? 5.0 : 0.0), 6.0, kind == StyleKind.Windows11 ? 1.5 : 4.0));
		}
		Brush quiet = Solid(line), strong = Solid(kind == StyleKind.Windows81 ? Color.FromArgb(0x60, 255, 255, 255) : accent);
		for (int i = 0; i < 4; i++)
		{
			double y = win.Y + 14.0 + i * 9.0;
			dc.DrawRoundedRectangle(i == 1 ? strong : kind == StyleKind.Windows81 ? Solid(Color.FromArgb(0x30, 255, 255, 255)) : quiet, null, new Rect(win.X + 5.0, y, i == 1 ? 20.0 : 15.0 + i % 2 * 3.0, 4.0), r > 0.0 ? 2.0 : 0.0, r > 0.0 ? 2.0 : 0.0);
			dc.DrawRoundedRectangle(quiet, null, new Rect(win.X + 38.0, y, 24.0 + i * 7 % 15, 3.0), r > 0.0 ? 1.5 : 0.0, r > 0.0 ? 1.5 : 0.0);
		}
		dc.DrawRoundedRectangle(Solid(accent), null, new Rect(win.Right - 14.0, win.Y + 13.5, 9.0, 5.0), r > 0.0 ? 2.5 : 0.0, r > 0.0 ? 2.5 : 0.0);
	}

	private static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

	private static Color Hex(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

	private static SolidColorBrush Solid(Color c)
	{
		SolidColorBrush b = new SolidColorBrush(c);
		b.Freeze();
		return b;
	}
}
