#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// --appstest <folder> tokens: only the macOS style gets the new design; the numbers are those of the specification, and the ones
// before those the shell really draws with; every colour can be read on what it stands on, in every
// colour theme and with accents of the user's own; "before" is what it was; the change works at once and back again; what it
// costs to ask. One picture: the states of a row, the letters and colours of each set, and
// the small picture beside the setting.
internal static class TokenDiagnostics
{
	private static AppSettings Dress(string profile, bool dark, bool before = false)
	{
		AppSettings s = new AppSettings { ShellLook = Look.Premium ? Look.PremiumId : Look.ClassicId, IconSet = "", AppCards = true };
		s = ShellProfileManager.BuildDefaultsForTest(profile, s).ApplyTo(s);
		s.MacDesign = before ? MacTokens.BeforeId : MacTokens.NewId;
		SettingsStore.DiagnosticsOverride = s;
		ShellStyle.ForTest = null;
		ShellTheme.ForceForTest(dark);
		ShellTheme.SyncRest();
		DarkRest.Sync();
		return s;
	}

	private static BitmapSource Draw(FrameworkElement e)
	{
		e.InvalidateVisual();
		e.UpdateLayout();
		RenderTargetBitmap r = new RenderTargetBitmap((int)Math.Ceiling(e.RenderSize.Width), (int)Math.Ceiling(e.RenderSize.Height), 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(e);
		r.Freeze();
		return r;
	}

	private static bool Same(BitmapSource a, BitmapSource b)
	{
		if (a.PixelWidth != b.PixelWidth || a.PixelHeight != b.PixelHeight)
		{
			return false;
		}
		byte[] x = new byte[a.PixelWidth * a.PixelHeight * 4], y = new byte[x.Length];
		a.CopyPixels(x, a.PixelWidth * 4, 0);
		b.CopyPixels(y, a.PixelWidth * 4, 0);
		return x.AsSpan().SequenceEqual(y);
	}

	internal static void Run(AppsDiagnostics.Test t)
	{
		// ----- who gets it
		foreach (string p in new[] { ShellProfileIds.MacOS, ShellProfileIds.Windows11, ShellProfileIds.Native, ShellProfileIds.Windows81, ShellProfileIds.Windows7 })
		{
			foreach (bool dark in new[] { true, false })
			{
				AppSettings s = Dress(p, dark);
				bool mac = p == ShellProfileIds.MacOS && Look.Premium;
				bool first = MacTokens.Now.New == mac && MacTokens.Cards.New == mac && ShellStyle.Fits("appearance.design", s) == mac && HubCatalog.StartSearchable(HubCatalog.Row("appearance.design")!, null) == mac;
				bool light = MacTokens.Now.Light == Daylight.On;
				Dress(p, dark, before: true);
				t.Check($"{p} {(dark ? "dark" : "light")}", first && light && !MacTokens.Now.New && !MacTokens.Cards.New, mac ? "new, and before when asked" : "always before, and no such row in the settings or their search");
			}
		}

		// ----- the numbers
		foreach ((bool light, string want) in new[]
		{
			(false, "1A1816 211F1C 2D2B28 3C3A36 4A4843 F0E9E0 BCB2A7 A69C91 86634B FFFFFF E0B793 CF9C74 FF8F85"),
			(true, "E6E2DD F4F1ED FFFFFF FFFFFF FFFFFF 1F1A16 5F5750 6E655D 86634B FFFFFF 8A5A38 86634B B3261E")
		})
		{
			MacSet m = MacSet.Of27(light, false, false, null, null);
			string got = string.Join(" ", new[] { m.Ground, m.Window, m.Card, m.Control, m.Raised, m.Ink, m.Ink2, m.Ink3, m.AccentFill, m.OnAccent, m.AccentInk, m.AccentLine, m.Danger }.Select(b => b.Color.ToString().Substring(3)));
			t.Check("colours of 2.1, " + (light ? "light" : "dark"), got == want, got == want ? "" : got + " instead of " + want);
			string washes = m.Wash1.Color + " " + m.Wash2.Color + " " + m.Wash3.Color + " " + m.Line.Color, asked = light ? "#122A1C10 #1E2A1C10 #302A1C10 #1A2A1C10" : "#12FFF1E2 #1EFFF1E2 #30FFF1E2 #14FFF1E2";
			t.Check("washes of 2.1, " + (light ? "light" : "dark"), washes == asked, washes == asked ? "" : washes);
		}
		static string N(FormattableString f) => FormattableString.Invariant(f);
		static string Sizes(MacSet m) => N($"{m.PanelPadding} {m.LargePadding} {m.TitleBarHeight} {m.ToolButtonHeight} {m.ToolInset} {m.ToolGap} {m.SideRowHeight} {m.SideRowInset} {m.MenuRowHeight} {m.MenuRowTouchHeight} {m.MenuSeparatorHeight} {m.SettingsRowHeight} {m.SettingsRowTwoHeight} {m.FileRowHeight} {m.ProcessRowHeight} {m.ControlHeight} {m.GapToBar}");
		static string Round(MacCorner c) => N($"{c.Outer}/{c.Gap}/{c.Inner}");
		static string Glass(MacGlass g) => N($"{g.Shrink} {g.Radius} {g.Saturation} {g.Tint} {g.Veil} {g.Read} {g.BandWide} {g.BandDark} {g.LensWide} {g.LensBend} {g.LensMix} {g.Grain} {g.RimOuter} {g.RimTop} {g.RimFoot} {g.RimSide} {g.Under} {g.Light}");
		void Same27(string what, string got, string want) => t.Check(what, got == want, got == want ? "" : got + " instead of " + want);
		MacSet now27 = MacSet.Of27(false, false, false, null, null);
		Same27("letters of 2.2", string.Join(", ", new[] { now27.TextLarge, now27.TextFigure, now27.TextTitle, now27.TextSubtitle, now27.TextBody, now27.TextBodyStrong, now27.TextNote, now27.TextSmall, now27.TextSmallStrong, now27.TextTiny }.Select(f => N($"{f.Size}/{f.Line} {f.Family.Source.Split(',')[0].Split(' ')[^1]} {f.Weight}"))),
			"26/34 Display SemiBold, 22/29 Display SemiBold, 17/23 Text SemiBold, 15/20 Text SemiBold, 13/18 Text Normal, 13/18 Text SemiBold, 12/16 Text Normal, 11/15 Small Normal, 11/15 Small SemiBold, 10/14 Small SemiBold");
		Same27("sizes of 2.3", Sizes(now27), "8 12 52 36 8 8 32 10 26 32 11 44 56 28 26 28 10");
		if (Look.Premium)
		{
			Same27("corners of 2.4", string.Join(" ", new[] { now27.PopupCorner, now27.MenuCorner, now27.PanelCorner, now27.LargeCorner, now27.WindowCorner, now27.BarCorner(48.0), now27.BarCorner(54.0), now27.BarCorner(78.0) }.Select(Round)) + " " + now27.ControlCorner, "10/4/6 12/5/7 16/8/8 24/12/12 8/10/8 14/4/10 15/4/11 22/4/18 7");
		}
		Same27("glass of 2.5", Glass(now27.GlassRegular) + " | " + Glass(now27.GlassClear), "8 3 1.8 0.16 0.05 4.5 6 0.06 10 8 0.5 1 0.18 0.55 0.45 0.19 0 0.55 | 4 3 1.45 0.08 0.04 4.5 6 0.06 10 8 0.5 1 0.18 0.55 0.45 0.19 0.35 0.4");
		Same27("shadows of 2.6", N($"{now27.ShadowFloat.Sigma} {now27.ShadowFloat.Down} {now27.ShadowFloat.Strength} | {now27.ShadowPanel.Sigma} {now27.ShadowPanel.Down} {now27.ShadowPanel.Strength}"), "6 2 0.1 | 24 10 0.4");
		MacSprings sp = now27.Springs;
		Same27("springs of 2.7", string.Join(" ", new[] { sp.Panel, sp.GrowWide, sp.GrowHigh, sp.Control, sp.Move, sp.Settle, sp.Large, sp.Leave, sp.Press, sp.Release, sp.Scroll, sp.Refuse }.Select(x => N($"{x.Time}/{x.Bounce}"))) + N($" {sp.FadeIn} {sp.FadeOut} {sp.HoverOut} {sp.PressOut}"),
			"0.24/0.1 0.22/0.15 0.17/0.15 0.21/0.21 0.28/0 0.3/0.15 0.32/0 0.2/0 0.15/0 0.28/0.25 0.17/0 0.15/0.76 0.12 0.1 0.18 0.3");

		// "before" against the places that draw today
		foreach (string p in new[] { ShellProfileIds.MacOS, ShellProfileIds.Windows11, ShellProfileIds.Windows81, ShellProfileIds.Windows7 })
		{
			AppSettings s = Dress(p, true, before: true);
			MacSet m = MacTokens.Now;
			FilesLook files = new FilesLook(ShellStyle.Now, false);
			double close = FilesKept.Get("close") == "1" ? 4.0 : 0.0;
			List<string> off = new List<string>();
			void Is(string what, double got, double want)
			{
				if (Math.Abs(got - want) > 0.001)
				{
					off.Add(N($"{what} {got} instead of {want}"));
				}
			}
			Is("settings row", m.SettingsRowHeight, PcSettingsWindow.RowH);
			Is("settings row of two lines", m.SettingsRowTwoHeight, PcSettingsWindow.RowH2);
			Is("file row", m.FileRowHeight, files.RowH + close);
			Is("side row", m.SideRowHeight, files.SideRowH + close);
			Is("process row", m.ProcessRowHeight, Sheet.RowHeight);
			Is("menu corner", m.MenuCorner.Outer, Look.MenuRadius.TopLeft);
			Is("menu row corner", m.MenuCorner.Inner, Look.MenuRowRadius.TopLeft);
			Is("popup corner", m.PopupCorner.Outer, Look.PopupRadius.TopLeft);
			Is("popup row corner", m.PopupCorner.Inner, Look.PopupRowRadius.TopLeft);
			Is("panel corner", m.PanelCorner.Outer, Look.PanelRadius.TopLeft);
			Is("large corner", m.LargeCorner.Outer, Look.PanelRadius.TopLeft);
			Is("card in it", m.LargeCorner.Inner, Look.CardRadius.TopLeft);
			Is("control corner", m.ControlCorner, Look.ControlRadius.TopLeft);
			ContextMenu menu = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"] };
			menu.Items.Add(TaskbarContextMenu.Leaf("One", delegate { }));
			menu.Items.Add(TaskbarContextMenu.Sep());
			TaskbarContextMenu.PrepareForInstantOpen(menu);
			Is("menu row", m.MenuRowHeight, ((FrameworkElement)menu.Items[0]).ActualHeight);
			Is("menu separator", m.MenuSeparatorHeight, ((FrameworkElement)menu.Items[1]).ActualHeight);
			if (Look.Premium)
			{
				foreach (string size in new[] { "Small", "Medium", "Large" })
				{
					s.TaskbarSize = size;
					TaskbarWindow b = new TaskbarWindow(p == ShellProfileIds.MacOS ? BarRole.One : BarRole.Whole) { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = 70.0 };
					b.Show();
					b.UpdateLayout();
					(double tall, double round) = b.QaIsland();
					Is("bar " + size, m.BarCorner(tall).Outer, round);
					b.Close();
				}
			}
			t.Check("before is today, " + p, off.Count == 0, string.Join("; ", off));
		}

		// ----- to be read
		double Of(SolidColorBrush a, SolidColorBrush b) => FlyoutPalette.Contrast(a.Color, b.Color);
		(string Name, ColorThemes.Tone? Tone, Color? Own)[] users = ColorThemes.All.Select(c => (c.Name, c.Id == ColorThemes.WarmId ? null : c.Tone, (Color?)null))
			.Concat(new[] { "#FFFF00", "#00FF40", "#0078D7", "#FFFFFF", "#000000", "#FF4081" }.Select(c => (c, (ColorThemes.Tone?)null, (Color?)(Color)ColorConverter.ConvertFromString(c)))).ToArray();
		t.Note("     least contrast:                ink    ink 2  ink 3  accent ink  ring   on accent  danger");
		foreach (bool light in new[] { false, true })
		{
			foreach ((string name, ColorThemes.Tone? tone, Color? own) in users)
			{
				MacSet m = MacSet.Of27(light, false, false, tone, own);
				double Least(SolidColorBrush ink) => Math.Min(Of(ink, m.Window), Of(ink, m.Card));
				double[] c = { Least(m.Ink), Least(m.Ink2), Least(m.Ink3), Least(m.AccentInk), Of(m.AccentLine, m.Window), Of(m.OnAccent, m.AccentFill), Least(m.Danger) };
				t.Check(((light ? "light " : "dark  ") + name).PadRight(24), c[0] >= 10.0 && c.Skip(1).All(v => v >= 4.49), string.Concat(c.Select(v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).PadLeft(7))));
			}
		}
		MacSet rest = MacSet.Of27(false, true, false, null, null), high = MacSet.Of27(false, false, true, null, null);
		t.Check("dark rest keeps its table", rest.Window.Color == DarkRestPalette.PanelColor && rest.Ink.Color == DarkRestPalette.InkColor && ReferenceEquals(rest.PanelBody, OsdWindow.CardBackground()) == DarkRest.Visuals);
		t.Check("high contrast is Windows' own", high.Ink.Color == SystemColors.WindowTextColor && high.Window.Color == SystemColors.WindowColor && high.AccentFill.Color == SystemColors.HighlightColor);
		t.Check("frozen", typeof(MacSet).GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Where(p => typeof(Brush).IsAssignableFrom(p.PropertyType)).All(p => new[] { high, MacSet.Of27(true, false, false, null, null), MacSet.Of27(false, false, false, users[3].Tone, null) }.All(m => p.GetValue(m) is Brush { IsFrozen: true })));
		t.Check("corners", MacTokens.Inner(12.0, 5.0, 6.0) == 7.0 && MacTokens.Inner(16.0, 8.0, 8.0) == 8.0 && MacTokens.Inner(10.0, 8.0, 6.0) == 6.0 && MacTokens.Inner(0.0, 4.0, 6.0) == 0.0);

		// ----- what asking costs
		Dress(ShellProfileIds.MacOS, true);
		_ = MacTokens.Now;
		foreach ((string what, string p, bool dark) in new[] { ("another light", ShellProfileIds.MacOS, false), ("another style", ShellProfileIds.Windows11, false), ("the cards of another style", ShellProfileIds.Windows11, true) })
		{
			Dress(p, dark);
			long a = Stopwatch.GetTimestamp();
			_ = what.StartsWith("the cards", StringComparison.Ordinal) ? MacTokens.Cards : MacTokens.Now;
			t.Note($"     made for {what}: {Stopwatch.GetElapsedTime(a).TotalMilliseconds:0.00} ms");
		}
		Dress(ShellProfileIds.MacOS, true);
		_ = MacTokens.Now;
		long from = Stopwatch.GetTimestamp();
		for (int i = 0; i < 100000; i++)
		{
			_ = MacTokens.Now;
		}
		double each = Stopwatch.GetElapsedTime(from).TotalMilliseconds / 100.0;
		t.Check("asking is cheap", each < 5.0, $"{each:0.00} us each time");
		t.Check("one set as long as nothing changes", ReferenceEquals(MacTokens.Now, MacTokens.Now));
		if (!Look.Premium)
		{
			return;
		}

		// ----- there and back, at once
		Dress(ShellProfileIds.MacOS, false);
		TaskbarWindow bar = new TaskbarWindow(BarRole.Menu) { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = 28.0 };
		bar.Show();
		MacTokens.Follow();   // (the shell gives each bar its colours before it shows)
		LevelCard level = new LevelCard();
		FrameworkElement card = level.QaCard("Speakers", "speakers", 62, false);
		BitmapSource levelNew = Draw(card);
		string titles = bar.QaTitles();
		t.Check("titles, new", titles == "17 SemiBold, 13 Normal, 26 SemiBold line 34, 15 SemiBold line 34", titles);
		t.Check("group, new", bar.QaGroupRows(out bool opens) == nameof(MacRow) && opens);
		foreach (int round in new[] { 1, 2 })
		{
			SettingsStore.DiagnosticsOverride!.MacDesign = MacTokens.BeforeId;
			MacTokens.Follow();
			titles = bar.QaTitles();
			t.Check($"titles, before ({round})", titles == "26 Normal, 15 Normal, 32 Light line 40, 15 Light line 40", titles);
			t.Check($"group, before ({round})", bar.QaGroupRows(out opens) == nameof(Button));
			BitmapSource back = Draw(level.QaCard("Speakers", "speakers", 62, false));
			t.Check($"level card, before ({round})", Same(back, Draw(new LevelCard().QaCard("Speakers", "speakers", 62, false))) && !Same(back, levelNew), "a card that was new looks like one that never was");
			SettingsStore.DiagnosticsOverride!.MacDesign = MacTokens.NewId;
			MacTokens.Follow();
			titles = bar.QaTitles();
			t.Check($"titles, new again ({round})", titles == "17 SemiBold, 13 Normal, 26 SemiBold line 34, 15 SemiBold line 34", titles);
			t.Check($"level card, new again ({round})", Same(levelNew, Draw(level.QaCard("Speakers", "speakers", 62, false))));
		}
		bar.Close();
		level.Close();

		// ----- a row in all its states
		StackPanel sheet = new StackPanel { Orientation = Orientation.Horizontal };
		foreach (MacSet m in new[] { MacSet.Of27(false, false, false, null, null), MacSet.Of27(true, false, false, null, null), rest, high })
		{
			StackPanel rows = new StackPanel { Width = 200.0 };
			foreach (string state in new[] { "At rest", "Under the mouse", "Held", "After a key" })
			{
				TextBlock text = new TextBlock { Text = state, Foreground = m.Ink, Margin = new Thickness(10.0, 0.0, 0.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
				m.TextBody.On(text);
				MacRow row = new MacRow(m, state, text, m.SideRowHeight, m.MenuCorner.Inner);
				row.QaState(state == "Under the mouse", state == "Held");
				Grid one = new Grid { Children = { row } };
				if (state == "After a key")
				{
					one.Children.Add(new Control { Style = MacRow.Ring(m, m.MenuCorner.Inner), IsHitTestVisible = false });
				}
				rows.Children.Add(one);
			}
			foreach ((string what, SolidColorBrush ink, MacFont font) in new[] { ("Large 26", m.Ink, m.TextLarge), ("Figure 22", m.Ink, m.TextFigure), ("Title 17", m.Ink, m.TextTitle), ("Subtitle 15", m.Ink, m.TextSubtitle), ("Body 13, a link", m.AccentInk, m.TextBody), ("Note 12, second line", m.Ink2, m.TextNote), ("Small 11, a caption", m.Ink3, m.TextSmall), ("Delete", m.Danger, m.TextBodyStrong) })
			{
				TextBlock text = new TextBlock { Text = what, Foreground = ink, Margin = new Thickness(10.0, 6.0, 0.0, 0.0) };
				font.On(text);
				rows.Children.Add(text);
			}
			WrapPanel steps = new WrapPanel { Margin = new Thickness(10.0, 10.0, 0.0, 0.0) };
			foreach (SolidColorBrush b in new[] { m.Ground, m.Window, m.Card, m.Control, m.Raised, m.AccentFill, m.AccentLine, m.Danger })
			{
				steps.Children.Add(new Border { Width = 20.0, Height = 20.0, Margin = new Thickness(0.0, 0.0, 2.0, 0.0), Background = b, BorderBrush = m.Line, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(m.ControlCorner) });
			}
			rows.Children.Add(steps);
			sheet.Children.Add(new Border { Background = m.Window, BorderBrush = m.Rim, BorderThickness = new Thickness(1.0), CornerRadius = m.PanelCorner.Round, Padding = new Thickness(m.PanelCorner.Gap), Margin = new Thickness(12.0), Child = rows });
		}
		// the small picture beside the setting, for both choices
		DrawingVisual small = new DrawingVisual();
		using (DrawingContext dc = small.RenderOpen())
		{
			for (int i = 0; i < 4; i++)
			{
				dc.PushTransform(new TranslateTransform(i * 194.0, 0.0));
				dc.PushClip(new RectangleGeometry(new Rect(0.0, 0.0, 186.0, 114.0), 6.0, 6.0));
				SceneArt.Draw(dc, PcSettingsWindow.QaScene("appearance.design", new Scene { Style = StyleKind.Mac, Dark = i < 2, Menu = true }, i % 2), new Size(186.0, 114.0), Color.FromRgb(0xA0, 0x6A, 0x4A));
				dc.Pop();
				dc.Pop();
			}
		}
		Border all = new Border { Background = Brushes.DimGray, Child = new StackPanel { Children = { sheet, new Border { Width = 768.0, Height = 114.0, Margin = new Thickness(12.0), HorizontalAlignment = HorizontalAlignment.Left, Background = new DrawingBrush(small.Drawing) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0.0, 0.0, 768.0, 114.0) } } } } };
		all.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		all.Arrange(new Rect(all.DesiredSize));
		t.Save(Draw(all), "rows");
	}
}

public partial class TaskbarWindow
{
	// (as high as the shell makes it, whatever the height of a test's window)
	internal (double High, double Round) QaIsland() => (TaskbarMetrics.BarHeight - 2.0 * AppIsland.Margin.Bottom, AppIsland.CornerRadius.TopLeft);

	internal string QaTitles() => FormattableString.Invariant($"{NetTitle.FontSize} {NetTitle.FontWeight}, {NetConnectionStatus.FontSize} {NetConnectionStatus.FontWeight}, {ClockBig.FontSize} {ClockBig.FontWeight} line {ClockBig.LineHeight}, {ClockSeconds.FontSize} {ClockSeconds.FontWeight} line {ClockSeconds.LineHeight}");

	// What the rows of a group of pins are, and whether the first one tells when it is pressed.
	internal string QaGroupRows(out bool opens)
	{
		GroupTile group = new GroupTile { Name = "Tools" };
		group.Members.Add(new PinnedTile { Name = "Notepad" });
		bool opened = false;
		Border panel = MacTokens.Now.New ? NewGroupPanel(group, _ => opened = true, _ => { }) : BuildGroupFlyout(group, null);
		Button row = ((StackPanel)panel.Child).Children.OfType<Button>().First();
		if (MacTokens.Now.New)
		{
			row.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, row));
		}
		opens = opened;
		return BuildGroupFlyout(group, null).Child is StackPanel s ? s.Children.OfType<Button>().First().GetType().Name : "";
	}
}
