#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

// The bar and the panels beside the clock on light Windows.
public partial class TaskbarWindow
{
	// The colour of the bar's body from the theme, before the surface makes the window itself see-through.
	private Color _barBody = TaskbarTheme.Fallback;

	private string BodyKind => HasIslands || _role == BarRole.Menu ? BarBody(SettingsStore.Current.TaskbarBody) is var kind && kind == GlassBack.GlassId && GlassBack.BarsPlain ? GlassBack.SolidId : kind : GlassBack.SolidId;

	// The picture behind a bar without a body is a light one.
	private bool _onBright;

	// Dark signs: on a light body, or straight on a light picture.
	private bool DayBar => Look.Premium && (BodyKind == GlassBack.NoneId ? _onBright && !SystemParameters.HighContrast : Daylight.On);

	private static Brush Lift(int step, bool day) => step switch
	{
		1 => day ? Daylight.Low1 : Look.Lift1,
		2 => day ? Daylight.Low2 : Look.Lift2,
		_ => day ? Daylight.Low3 : Look.Lift3
	};

	private void OnThemeChanged(object? sender, EventArgs e) => ApplyTaskbarColor();

	private static readonly byte[] Whites = { 0x20, 0x22, 0x24, 0x2A, 0x2E, 0x32, 0x36, 0x38, 0x55, 0x66, 0xAA, 0xB3, 0xB8, 0xC4, 0xCC, 0xD2, 0xD6, 0xDD, 0xEE };

	private Brush GroupInk => Daylight.On ? Daylight.Ink : Brushes.White;

	// The dark inks on the bar. The panels that hang from it take the same; they carry their own when they are not of a kind
	// (a bar without a body follows the picture behind it, its panels follow Windows).
	private void ApplyDaylight()
	{
		bool day = Daylight.On, bar = DayBar;
		foreach (FrameworkElement? panel in new FrameworkElement?[] { TaskOverflowPopup.Child as FrameworkElement, OverflowPopup.Child as FrameworkElement, NetworkFlyoutRoot, NetworkCommandRoot, VolumeFlyoutRoot, SoundCommandRoot, ClockFlyoutRoot })
		{
			if (panel != null)
			{
				Own(panel.Resources, day, day != bar);
			}
		}
		foreach (byte a in Whites)
		{
			SwapInk("TB.W" + a.ToString("X2"), Daylight.At(a, bar));
		}
		if (bar)
		{
			foreach ((string key, object ink) in DayInks())
			{
				SwapInk(key, ink);
			}
		}
		if (Look.Premium)
		{
			base.Resources["TB.PopupEdge"] = day ? Daylight.Rim : Look.Rim;
			if (day)
			{
				base.Resources["TB.FlyoutBg"] = Fz(Daylight.Body(_barBody));
			}
		}
		_tray?.SetDay(bar);
		if (NotifySign(_trayPx > 0 ? _trayPx : 20) is ImageSource sign)
		{
			NotifIcon81.Source = sign;
		}
	}

	private static IEnumerable<(string, object)> DayInks()
	{
		foreach (string key in new[] { "TB.Ink", "TB.DayInk", "TB.ChevronInk", "TB.GlyphInk", "TB.HeadInk" })
		{
			yield return (key, Daylight.Ink);
		}
		Color accent = Daylight.Accent(StartAccent.Color(), 3.2);
		yield return ("TB.InkSoft", Daylight.Ink2);
		yield return ("TB.AddressBorder", Daylight.At(0x50, true));
		yield return ("TB.SliderTrack", Daylight.At(0x30, true));
		yield return ("TB.SliderTrackBorder", Brushes.Transparent);
		yield return ("TB.DayKnob", Brushes.White);
		yield return ("TB.Accent", Fz(accent));
		yield return ("TB.AccentDim", Fz(Color.FromArgb(0xC8, accent.R, accent.G, accent.B)));
		yield return ("TB.RestIcons", RestFlag.Light);
	}

	private void Own(ResourceDictionary r, bool day, bool apart)
	{
		if (!apart)
		{
			if (!r.Contains("TB.Ink"))
			{
				return;
			}
			foreach (byte a in Whites)
			{
				r.Remove("TB.W" + a.ToString("X2"));
			}
			foreach ((string key, object _) in DayInks())
			{
				r.Remove(key);
			}
			foreach (string key in Lifts.Keys)
			{
				r.Remove(key);
			}
			return;
		}
		foreach (byte a in Whites)
		{
			r["TB.W" + a.ToString("X2")] = Daylight.At(a, day);
		}
		foreach ((string key, object ink) in DayInks())
		{
			r[key] = day ? ink : base.Resources[key];   // (still the bar's own, before it turns)
		}
		foreach ((string key, int step) in Lifts)
		{
			r[key] = Lift(step, day);
		}
	}

	private static readonly Dictionary<string, int> Lifts = new Dictionary<string, int>
	{
		["TB.BtnHover"] = 1, ["TB.BtnActive"] = 2, ["TB.BtnPressed"] = 3, ["TB.GlyphHover"] = 1, ["TB.GlyphPressed"] = 3
	};

	// The clock's and the sound's panel (and the Action Center, which has the same tones).
	internal static (double Ink, double Quiet, double Link, double Chosen, double Fill) QaDayTones(Color themeBase, Color accent)
	{
		TrayFlyoutSurface t = DayFlyoutTones(themeBase, accent);
		Color[] under = ((LinearGradientBrush)t.Body).GradientStops.Select(g => g.Color).Append(((SolidColorBrush)t.Footer).Color).ToArray();
		double Least(Color ink) => under.Min(u => FlyoutPalette.Contrast(ink, u));
		return (Least(Daylight.InkColor), Least(Daylight.Ink2.Color), Least(((SolidColorBrush)t.Link).Color), FlyoutPalette.Contrast(Colors.White, ((SolidColorBrush)t.Selection).Color), Least(Daylight.Accent(accent, 3.2)));
	}

	private static TrayFlyoutSurface DayFlyoutTones(Color themeBase, Color accent)
	{
		Color link = Daylight.Accent(accent, 4.6), chosen = HubPalette.UntilContrast(accent, Colors.White, 4.5, darker: true);
		return new TrayFlyoutSurface(
			ActionCenter.DayBody(themeBase, accent),
			Fz(Daylight.Body(accent, 0.925)),
			Daylight.Rim,
			Fz(link),
			Fz(chosen),
			Brushes.White,
			Daylight.At(0x24, true),
			Daylight.Low1,
			Daylight.Low3,
			Daylight.Ink,
			Daylight.Ink2,
			SettingsGlyph.Gear(link));
	}

	private void ApplyDayNetworkPalette(TrayFlyoutSurface day, Color accent)
	{
		base.Resources["TB.NetworkBackground"] = day.Body;
		base.Resources["TB.NetworkHeader"] = Daylight.Low1;
		base.Resources["TB.NetworkFooter"] = day.Footer;
		base.Resources["TB.NetworkBorder"] = day.Border;
		base.Resources["TB.NetworkLink"] = day.Link;
		base.Resources["TB.NetworkState"] = Daylight.Low1;
		base.Resources["TB.NetworkWifiTile"] = base.Resources["TB.NetworkConnectionsTile"] = base.Resources["TB.NetworkTroubleshootTile"] = Daylight.Low2;
	}

	// The apps of a group: the same panel as the ones that did not fit on the bar.
	private RimBorder PremiumGroupPanel(StackPanel apps)
	{
		RimBorder panel = new RimBorder
		{
			Glass = true,
			Background = (Brush)base.Resources["TB.FlyoutBg"],
			BorderBrush = (Brush)base.Resources["TB.PopupEdge"],
			BorderThickness = new Thickness(1.0),
			CornerRadius = Look.MenuRadius,
			Padding = new Thickness(12.0),
			Child = apps
		};
		// (a panel made in code hangs from no bar, so it carries what its rows ask for)
		foreach (string key in new[] { "TB.Ink", "TB.W20", "TB.W38" })
		{
			panel.Resources[key] = key == "TB.Ink" ? GroupInk : Daylight.At(Convert.ToByte(key.Substring(4), 16), Daylight.On);
		}
		return panel;
	}
}
