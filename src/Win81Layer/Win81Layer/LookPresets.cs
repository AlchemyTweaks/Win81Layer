#nullable enable

using System;
using System.Linq;

namespace Win81Layer;

// Ready looks: the colours, the glass, the bar and the movement in one click. They sit on top of the style (macOS, Windows 8.1 ...)
// and never touch the wallpaper, the icons, the sounds, the pointers or the pins. What was there before the first one is kept
// and comes back with "Put mine back".
internal static class LookPresets
{
	internal sealed record Preset(string Id, string Name, string Line, string Theme, string Glass, string Bar, string Motion = "Fast", bool Widgets = true, bool Magnify = true);

	internal static readonly Preset[] All =
	{
		new Preset("studio", "Studio", "Warm frosted glass, the launcher's own look.", ColorThemes.WarmId, GlassBack.GlassId, GlassBack.GlassId),
		new Preset("minimal", "Minimal", "Quiet greys, only the icons on your picture, no widgets.", "graphite", GlassBack.GlassId, "None", Widgets: false, Magnify: false),
		new Preset("alchemy", "Alchemy", "Near black, silver text and a line of amber.", "alchemy", GlassBack.GlassId, GlassBack.GlassId),
		new Preset("midnight", "Midnight glass", "Deep indigo under light glass.", "midnight", GlassBack.ClearId, GlassBack.ClearId),
		new Preset("velvet", "Velvet", "Burgundy, frosted, with a soft bar.", "burgundy", GlassBack.GlassId, GlassBack.GlassId),
		new Preset("grove", "Grove", "Dark green, light glass.", "forest", GlassBack.ClearId, GlassBack.GlassId),
		new Preset("harbour", "Harbour", "Steel blue greys, frosted.", "steel", GlassBack.GlassId, GlassBack.GlassId),
		new Preset("dusk", "Dusk", "Plum under light glass, only the icons on your picture.", "plum", GlassBack.ClearId, "None")
	};

	internal static Preset? Active(AppSettings s) => All.FirstOrDefault(p => ColorThemes.IdOf(s.ColorTheme) == p.Theme && GlassBack.KindOf(s.PanelGlass) == p.Glass
		&& TaskbarWindow.BarBody(s.TaskbarBody) == p.Bar && s.MotionMode == p.Motion && s.DesktopWidgets == p.Widgets && s.TaskbarMagnify == (p.Magnify && Dock(s)));

	// The icons grow under the pointer only where the bar is a dock.
	private static bool Dock(AppSettings s) => TaskbarWindow.WantsMenuBar(s);

	internal static void Apply(AppSettings s, Preset p)
	{
		if (string.IsNullOrEmpty(s.LookBefore))
		{
			s.LookBefore = Keep(s);
		}
		s.ColorTheme = p.Theme;
		s.PanelGlass = p.Glass;
		s.TaskbarBody = p.Bar;
		s.MotionMode = p.Motion;
		s.DesktopWidgets = p.Widgets;
		s.TaskbarMagnify = p.Magnify && Dock(s);
	}

	internal static string Keep(AppSettings s) => string.Join("|", s.ColorTheme, s.ColorOwn, s.PanelGlass, s.TaskbarBody, s.MotionMode, s.DesktopWidgets ? "1" : "0", s.TaskbarMagnify ? "1" : "0");

	internal static bool PutBack(AppSettings s)
	{
		string[] v = (s.LookBefore ?? "").Split('|');
		s.LookBefore = "";
		if (v.Length != 7)
		{
			return false;
		}
		s.ColorTheme = v[0];
		s.ColorOwn = v[1];
		s.PanelGlass = v[2];
		s.TaskbarBody = v[3];
		s.MotionMode = v[4];
		s.DesktopWidgets = v[5] == "1";
		s.TaskbarMagnify = v[6] == "1";
		return true;
	}
}
