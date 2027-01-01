#nullable enable

using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// "Colours and ready looks": the ready looks, the tone of the dark colours, and a tone of one's own with a picture that follows
// the sliders. The colours are read once at start, so the page offers the restart (about three seconds) once they differ.
public partial class PcSettingsWindow
{
	private ScrollViewer ColorsPage()
	{
		AppSettings s = SettingsStore.FastSnapshot;
		Pg pg = new Pg(this, "appearance/colors");
		StackPanel ask = new StackPanel();
		void Follow() => ask.Visibility = ColorThemes.Differs(SettingsStore.FastSnapshot) ? Visibility.Visible : Visibility.Collapsed;

		pg.Header("Ready looks");
		LookPresets.Preset? on = LookPresets.Active(s);
		WrapPanel ready = new WrapPanel();
		foreach (LookPresets.Preset p in LookPresets.All)
		{
			ready.Children.Add(ToneTile(p.Name, p.Line, ColorThemes.Of(p.Theme, null), on == p, p.Bar != "None", delegate
			{
				HubSettings.Update(x => LookPresets.Apply(x, p));
				Restyle();
			}));
		}
		pg.Add(CustomRow("colors.ready", ready));
		if (!string.IsNullOrEmpty(s.LookBefore))
		{
			pg.Add(ButtonRow("colors.putback", "Put mine back", delegate
			{
				HubSettings.Update(x => LookPresets.PutBack(x));
				Restyle();
			}, "The colours, the glass, the bar and the movement you had before the first ready look"));
		}

		pg.Header("Colours");
		string id = ColorThemes.IdOf(s.ColorTheme);
		WrapPanel tones = new WrapPanel();
		foreach (ColorThemes.Theme t in ColorThemes.All)
		{
			tones.Children.Add(ToneTile(t.Name, null, t.Id == ColorThemes.WarmId ? null : t.Tone, id == t.Id, true, delegate { Pick(t.Id, null); }));
		}
		tones.Children.Add(ToneTile("From your picture", "The tone of your desktop picture. The picture itself stays as it is", ColorThemes.Of(ColorThemes.PictureId, id == ColorThemes.PictureId ? s.ColorOwn : null), id == ColorThemes.PictureId, true, delegate
		{
			Pick(ColorThemes.PictureId, ColorThemes.Text(ColorThemes.FromPicture(TaskbarTheme.WallpaperPath())));
		}));
		tones.Children.Add(ToneTile("Your own", null, ColorThemes.Of(ColorThemes.OwnId, s.ColorOwn), id == ColorThemes.OwnId, true, delegate
		{
			// starts from the colours that are on
			ColorThemes.Tone from = ColorThemes.Of(id, s.ColorOwn) ?? ColorThemes.All[0].Tone;
			Pick(ColorThemes.OwnId, ColorThemes.Text(from));
		}));
		pg.Add(CustomRow("colors.tones", tones));

		if (id is ColorThemes.OwnId or ColorThemes.PictureId)
		{
			ColorThemes.Tone now = ColorThemes.Parse(s.ColorOwn);
			TonePicture big = new TonePicture { Width = 300.0, Height = 168.0, Tone = now, HorizontalAlignment = HorizontalAlignment.Left };
			void Set(ColorThemes.Tone t)
			{
				now = t;
				big.Tone = t;
				big.InvalidateVisual();
			}
			void Save()
			{
				string text = ColorThemes.Text(now);
				HubSettings.Update(delegate(AppSettings x) { x.ColorOwn = text; });
				Follow();
			}
			pg.Add(CustomRow(null, big));
			static string Hue(int v) => v + "\u00b0";
			static string Part(int v) => v == 0 ? "None" : v + " %";
			pg.Add(SliderRow("colors.hue", 0.0, 359.0, now.Hue, v => { Set(now with { Hue = v }); Save(); }, Hue));
			pg.Add(SliderRow("colors.tint", 0.0, 300.0, now.Tint * 100.0, v => { Set(now with { Tint = v / 100.0 }); Save(); }, Part));
			pg.Add(SliderRow("colors.accenthue", 0.0, 359.0, now.AccentHue, v => { Set(now with { AccentHue = v }); Save(); }, Hue));
			pg.Add(SliderRow("colors.accent", 0.0, 200.0, now.Accent * 100.0, v => { Set(now with { Accent = v / 100.0 }); Save(); }, Part));
		}
		Button go = HubButton("Use them now", delegate { HostApp?.RestartShell("other colours"); }, accent: true);
		AutomationProperties.SetName(go, "Use the colours now: restarts the launcher");
		ask.Children.Add(RowShell("New colours are ready", "The launcher starts again with them, in about three seconds. Your windows stay open", null, go, out _));
		pg.Add(ask);
		Follow();
		return pg.Done();

		void Pick(string theme, string? own)
		{
			HubSettings.Update(delegate(AppSettings x)
			{
				x.ColorTheme = theme;
				x.ColorOwn = own ?? x.ColorOwn;
			});
			NeedRest();
			RebuildCurrentPage();
		}

		void Restyle()
		{
			GlassBack.Reload();
			OtherFrames.Follow();
			TaskbarWindow.RaiseTaskbarColorChanged(invalidateWallpaper: false);
			HostApp?.ApplyLookPreset();
			NeedRest();
			RebuildCurrentPage();
		}
	}

	// The tones are those of Dark rest, so choosing one turns it on (without its wallpaper, unless that was asked for).
	private void NeedRest()
	{
		if (!SettingsStore.ReadOnlyDiagnostics && !SeasonalTheme.IsRest(SeasonalTheme.NormalizeId(SettingsStore.FastSnapshot.SeasonalActive)))
		{
			ApplySeason(SeasonalTheme.Rest);
		}
	}

	// A small desktop in the colours of a tone, its name under it.
	private Button ToneTile(string name, string? tip, ColorThemes.Tone? tone, bool selected, bool bar, Action click)
	{
		Border frame = new Border
		{
			Child = new TonePicture { Tone = tone, Bar = bar, Width = 136.0, Height = 78.0 },
			CornerRadius = Look.Round(11.0),
			Padding = new Thickness(2.0),
			BorderThickness = new Thickness(2.0),
			BorderBrush = selected ? new SolidColorBrush(ColorThemes.Make(tone, "accentLine")) : Brushes.Transparent
		};
		StackPanel all = new StackPanel();
		all.Children.Add(frame);
		all.Children.Add(new TextBlock
		{
			Text = name,
			FontFamily = SegoeUi,
			FontSize = 12.0,
			FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
			Foreground = selected ? _pal.Ink : _pal.Ink2,
			HorizontalAlignment = HorizontalAlignment.Center,
			TextTrimming = TextTrimming.CharacterEllipsis,
			Margin = new Thickness(0.0, 5.0, 0.0, 0.0)
		});
		Button b = new Button
		{
			Template = _pal.PlainTemplate,
			Style = BareButton,
			Content = all,
			Width = 144.0,
			Margin = new Thickness(0.0, 0.0, 9.0, 10.0),
			Cursor = Cursors.Hand,
			ToolTip = tip
		};
		b.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "Metro81.Focus");
		AutomationProperties.SetName(b, name + (selected ? ", selected" : ""));
		b.Click += delegate { click(); };
		return b;
	}
}

// A desktop in small: the bar at the top, a panel with two lines and a button, the dock.
internal sealed class TonePicture : FrameworkElement
{
	internal ColorThemes.Tone? Tone;

	internal bool Bar = true;

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, k = w / 112.0;
		if (w < 1.0 || h < 1.0)
		{
			return;
		}
		SolidColorBrush C(string name) => ColorMath.Frozen(ColorThemes.Make(Tone, name));
		Color under = ColorThemes.Make(Tone, "accent"), deep = ColorThemes.Make(Tone, "canvas");
		LinearGradientBrush back = new LinearGradientBrush(deep, Color.FromRgb((byte)((under.R + deep.R) / 2), (byte)((under.G + deep.G) / 2), (byte)((under.B + deep.B) / 2)), 50.0);
		back.Freeze();
		double r = Look.Premium ? 8.0 * k : 0.0;
		dc.PushClip(new RectangleGeometry(new Rect(0.0, 0.0, w, h), r, r));
		dc.DrawRectangle(back, null, new Rect(0.0, 0.0, w, h));
		dc.DrawRectangle(C("panel"), null, new Rect(0.0, 0.0, w, 6.0 * k));
		Pen edge = new Pen(C("outline"), 1.0);
		edge.Freeze();
		void Box(string name, double x, double y, double bw, double bh, double br, bool line = false)
		{
			dc.DrawRoundedRectangle(C(name), line ? edge : null, new Rect(x * k, y * k, bw * k, bh * k), br * k, br * k);
		}
		Box("popup", 56, 11, 49, 34, 5, line: true);
		Box("text", 61, 16, 24, 2.6, 1.3);
		Box("text2", 61, 21.5, 34, 2.6, 1.3);
		Box("card", 61, 28, 18, 12, 3);
		Box("accentFill", 82, 28, 18, 12, 3);
		Box("text", 87, 33, 8, 2, 1);
		if (Bar)
		{
			Box("panel", 28, 51, 56, 10, 4, line: true);
		}
		foreach ((string name, int i) in new[] { "accentLine", "text2", "accentFill", "outline", "text2" }.Select((n, i) => (n, i)))
		{
			Box(name, 33 + i * 9.5, 53.2, 5.6, 5.6, 1.8);
		}
		dc.Pop();
	}
}
