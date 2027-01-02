using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

#nullable enable annotations

namespace Win81Layer;

// Appearance: the four looks (their only home), one accent palette, pictures, pointers, icons and sounds, motion and
// the window frames (the old Desktop composition page, compacted). Behaviour and the App.ApplyXxx hooks are those of the
// earlier Launcher and Desktop composition pages.
public sealed partial class PcSettingsWindow
{
	// The Metro tile colours (the Start screen's 8.1 palette): the accent swatches and the Start background colours.
	private static readonly string[] Palette = new string[20]
	{
		"#512BD4", "#6A2C91", "#8E2DC0", "#A61E5A", "#C81E5B", "#E3008C", "#E81123", "#EF6950", "#FF8C00", "#C19C00",
		"#10893E", "#00B294", "#00B7C3", "#0091F7", "#2672EC", "#4617B4", "#1F1F1F", "#5A3E85", "#B146C2", "#767676"
	};

	// The authentic Windows 8.1 window-border colours (Control Panel > Personalization > Color): the window-frame
	// colours when frames use their own colour.
	private static readonly string[] AuthenticAccents = new string[15]
	{
		"#8C8C8C", "#86C5E8", "#EAA3CB", "#E8CB4C", "#A6C64F", "#7FD0C9", "#EFA24C",
		"#F17E75", "#EA55A0", "#45C06A", "#C39BE8", "#5DB0EF", "#9296EC", "#BBAE9E", "#F5F5F5"
	};

	// Look first (the three looks, their status, and the Dark rest options one level down), then Colour,
	// Pictures, Pointers, Icons & sounds, Motion and More: the first screen shows what people change most.
	private ScrollViewer AppearancePage()
	{
		AppSettings s = SettingsStore.Load();
		Pg pg = new Pg(this, "appearance");
		BuildLookSection(pg, s);
		pg.Header("Colour");
		pg.Add(CustomRow("appearance.accent", AccentSwatches(frames: false)));
		pg.Add(ToggleRow("appearance.frameaccent", s.FrameAccentSeparate, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.FrameAccentSeparate = on; });
			AfterAccentChange();
			RebuildCurrentPage();
		}, "Off: window frames and captions use the accent above. On: they keep a colour of their own from the Windows 8.1 window-border palette."));
		if (s.FrameAccentSeparate)
		{
			pg.Add(CustomRow(null, AccentSwatches(frames: true)));
		}
		pg.Header("Pictures");
		pg.Add(DrillRow("appearance.pictures", null, delegate { Navigate("appearance/pictures", null, push: true); }, "A gallery made for your screen"));
		pg.Add(LinkRow("appearance.background", "Picture, solid colour or slideshow (Windows)"));
		pg.Add(PictureFitRow());
		pg.Add(Win81WallpaperRow(s));
		pg.Add(LockScreenRow());
		pg.Add(LinkRow("appearance.accountpicture"));
		pg.Header("Pointers");
		pg.Add(DrillRow("appearance.pointers", PointerChoiceLabel(s), delegate { Navigate("appearance/pointers", null, push: true); }));
		pg.Header("Icons & sounds");
		(string Id, string Label)[] sets = IconSets.Choices();
		pg.Add(SegmentedRow("appearance.icons", sets.Select(c => c.Label).ToArray(), Array.FindIndex(sets, c => c.Id == IconSets.Choice(s)), delegate(int i)
		{
			IconSets.Choose(sets[i].Id);
			RebuildCurrentPage();
		}, "Folders, drives, This PC, the Recycle Bin and the programs the set has a picture of, everywhere at once. \"Original\" brings all of them back. Plain folders and drives change for every account on this PC; folders that show a preview of their contents stay yellow."));
		if (IconSets.Active(s) != null)
		{
			pg.Add(ToggleRow("appearance.iconshape", IconSets.Shapes(s), delegate(bool on)
			{
				SettingsStore.Update(delegate(AppSettings x) { x.IconSetShape = on; });
				AppIconOverrides.RefreshAllSurfaces();
			}, "Programs the set has no picture of keep their own logo, on a rounded tile like the others. On the bar and in Start."));
		}
		pg.Add(ToggleRow("appearance.deskfolders", s.IconDesktopFolders, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.IconDesktopFolders = on; });
			SettingsWorld.Current.ApplyShellIcons();
		}, "For the icons chosen above: folders on the desktop show them too, instead of a preview of what is inside. Each gets a small hidden file, which goes away with this switch or with \"Original\"."));
		pg.Add(ButtonRow("appearance.iconfolder", "Open folder", IconSets.OpenFolder, "Put a folder with .png or .ico files here to choose it above. A file called like a program, discord.png say, stands for that program"));
		pg.Add(ToggleRow("appearance.shellicons", s.ReplaceSystemIcons && IconSets.Active(s) == null, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.ReplaceSystemIcons = on; x.IconSet = ""; });
			SettingsWorld.Current.ApplyShellIcons();
			AppIconOverrides.RefreshAllSurfaces();
		}, "The icons of Windows 8.1 for This PC, Recycle Bin, Network, Control Panel and your user folder. Turn off to restore the original Windows icons."));
		pg.Add(ToggleRow("appearance.appicons", s.Replace81AppIcons && IconSets.Active(s) == null, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.Replace81AppIcons = on; x.IconSet = ""; });
			SettingsWorld.Current.ApplyShellIcons();
			AppIconOverrides.RefreshAllSurfaces();
		}, "The icons of Windows 8.1 and Office 2013 on Start tiles, the all-apps list and taskbar pins. Swaps live."));
		pg.Add(SoundsRow("appearance.sounds"));
		pg.Add(ButtonRow("appearance.soundfolder", "Open folder", SoundSets.OpenFolder, "Put a folder with .wav files here to choose it above"));
		pg.Header("Motion");
		pg.Add(KnobRow("appearance.motion"));
		pg.Add(DrillRow("appearance.frames", CompositionProfiles.Resolve(DesktopComposition.Mode).Name, delegate { Navigate("appearance/frames", null, push: true); }));
		pg.Header("More");
		pg.Add(LinkRow("appearance.wincolors"));
		pg.Add(LinkRow("appearance.themes"));
		return pg.Done();
	}

	// On two pages: here and under Sound. A choice is heard at once.
	private FrameworkElement SoundsRow(string id)
	{
		(string Id, string Label)[] sets = SoundSets.Choices();
		return SegmentedRow(id, sets.Select(c => c.Label).ToArray(), Array.FindIndex(sets, c => c.Id == SoundSets.Choice(SettingsStore.FastSnapshot)), delegate(int i)
		{
			SoundSets.Choose(sets[i].Id);
			SoundSets.Play(sets[i].Id);
		}, "What Windows plays for notifications, warnings and devices. An event a set has no sound for keeps Windows' own, and \"Original\" brings your sound scheme back.");
	}

	private static string PointerChoiceLabel(AppSettings s)
	{
		try
		{
			string id = PointerScheme.Choice(s);
			return PointerSets.IsSet(id) ? PointerSets.NameOf(id) : PointerScheme.Choices().First(c => c.Id == id).Label;
		}
		catch
		{
			return string.Empty;
		}
	}

	// ===== Look: light / dark / Dark rest =====

	private WrapPanel? _seasonTiles;

	private TextBlock? _seasonStatus;

	private FrameworkElement? _restWallpaperRow;

	private bool _seasonBusyUi;

	private int _seasonTilesGen = -1;

	// The three looks (applied at once), a line that says what comes back after Dark rest, and the way to its options.
	private void BuildLookSection(Pg pg, AppSettings s)
	{
		pg.Header("Look");
		pg.Add(DrillRow("appearance.style", ShellProfileManager.Known.ActiveProfileName, delegate { Navigate("launcher", "launcher.profile", push: true); }, "macOS, Windows 8.1, Windows 7 or Windows itself, with one click"));
		if (Look.Premium)
		{
			pg.Add(DrillRow("appearance.colors", ColorThemes.NameOf(s), delegate { Navigate("appearance/colors", null, push: true); }, "Ready looks with one click, other colours, or your own"));
		}
		StackPanel look = new StackPanel();
		_seasonTiles = new WrapPanel { Orientation = Orientation.Horizontal };
		_seasonTilesGen = _buildGen;
		look.Children.Add(_seasonTiles);
		_seasonStatus = new TextBlock
		{
			Foreground = _pal.Ink2,
			FontFamily = SegoeUi,
			FontSize = 12.0,
			TextWrapping = TextWrapping.Wrap,
			Margin = new Thickness(0.0, 8.0, 0.0, 0.0),
			Text = LookStatus()
		};
		FollowStatus();
		look.Children.Add(_seasonStatus);
		pg.Add(CustomRow("appearance.look", look));
		_restWallpaperRow = null;
		RebuildSeasonTiles();
		pg.Add(ShellLookRow(s));
		if (ShellStyle.Fits("appearance.design", s))   // (not even counted at the foot of the page in the other styles)
		{
			string[] designs = { MacTokens.NewId, MacTokens.BeforeId };
			pg.Add(SegmentedRow("appearance.design", designs, s.MacDesign == MacTokens.BeforeId ? 1 : 0, delegate(int i)
			{
				SettingsStore.Update(delegate(AppSettings x) { x.MacDesign = designs[i]; });
				MacTokens.Follow();
			}, "The new design of the macOS style: warm colours, calmer rows and letters. \"Before\" brings back the look it had until now, at once and without a restart. The other styles are not touched by it."));
		}
		if (Look.Premium)
		{
			string[] glassVals = { GlassBack.GlassId, GlassBack.ClearId, GlassBack.SolidId };
			pg.Add(ChoiceRow("appearance.glass", new[] { "Frosted glass", "Light glass", "Solid" }, Math.Max(0, Array.IndexOf(glassVals, GlassBack.KindOf(s.PanelGlass))), delegate(int i)
			{
				string v = glassVals[i];
				SettingsStore.Update(delegate(AppSettings x) { x.PanelGlass = v; });
				GlassBack.Reload();
				OtherFrames.Follow();
				TaskbarWindow.RaiseTaskbarColorChanged(invalidateWallpaper: false);
				Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)SyncRestSkin);   // (this window's own side)
			}, "Glass is made once from what is behind a panel when it opens, so it costs nothing while the panel is up. Its light is held back so text stays readable over any window. The taskbar has its own choice under Desktop & taskbar.", width: 200.0));
			string[] whenVals = { "", WindowGlass.FrontId, WindowGlass.OffId };
			pg.Add(ChoiceRow("appearance.windowglass", new[] { "Always", "Only the window in front", "Off" }, Math.Max(0, Array.IndexOf(whenVals, s.WindowGlassWhen ?? "")), delegate(int i)
			{
				string v = whenVals[i];
				SettingsStore.Update(delegate(AppSettings x) { x.WindowGlassWhen = v; });
				WindowGlass.Follow();
				FilesWindow.Restyle();
				SmallApp.Restyle();
				OtherFrames.Follow();
				Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)SyncRestSkin);
			}, "Files, Activity, Quick Look and this window. The graphics card makes it, and only when something behind it changes. It rests by itself on battery and while a game runs.", width: 200.0));
		}
		pg.Add(DrillRow("appearance.rest", null, delegate { Navigate("appearance/rest", null, push: true); }, "Wallpaper, pointers and calmer motion of Dark rest"));
	}

	// The launcher's style: read once at start, so another choice shows "Restart now" until the running launcher matches.
	private FrameworkElement ShellLookRow(AppSettings s)
	{
		StackPanel host = new StackPanel();
		StackPanel ask = new StackPanel();
		void Follow(bool classic) => ask.Visibility = classic == Look.Premium ? Visibility.Visible : Visibility.Collapsed;
		bool isClassic = string.Equals(s.ShellLook, Look.ClassicId, StringComparison.OrdinalIgnoreCase);
		host.Children.Add(SegmentedRow("appearance.shelllook", new string[2] { "Rounded", "Square" }, isClassic ? 1 : 0, delegate(int i)
		{
			HubSettings.Update(delegate(AppSettings x) { x.ShellLook = i == 1 ? Look.ClassicId : Look.PremiumId; });
			Follow(i == 1);
		}, "Rounded: floating panels with soft corners, as on a Mac and in Windows 11. Square: flat with sharp corners, as in Windows 8.1 and 7. A style sets it by itself."));
		Button now = HubButton("Restart now", delegate { HostApp?.RestartShell("asked in PC settings"); });
		AutomationProperties.SetName(now, "Restart the launcher now");
		ask.Children.Add(Separator());
		ask.Children.Add(RowShell("Restart the launcher", "The new style starts with it", null, now, out _));
		host.Children.Add(ask);
		Follow(isClassic);
		return host;
	}

	// Appearance › Dark rest options.
	private ScrollViewer RestOptionsPage()
	{
		AppSettings s = SettingsStore.Load();
		Pg pg = new Pg(this, "appearance/rest");
		BuildRestSection(pg, s);
		LookStatusLine(pg);
		return pg.Done();
	}

	// "" while the look is plain light or dark: there is nothing to say then.
	private static string LookStatus()
	{
		SeasonalStatus s = SeasonalTheme.Describe();
		return s.ActiveId.Length == 0 && !s.Busy && !s.Unreadable && s.Phase == SeasonalTheme.PhaseIdle ? "" : SeasonalTheme.StatusText(s);
	}

	private void FollowStatus()
	{
		if (_seasonStatus != null)
		{
			_seasonStatus.Visibility = _seasonStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		}
	}

	// The look's status under the options of a drill-in (what comes back after it; a picture that could not be used).
	private void LookStatusLine(Pg pg)
	{
		_seasonStatus = new TextBlock
		{
			Foreground = _pal.Ink2,
			FontFamily = SegoeUi,
			FontSize = 12.0,
			TextWrapping = TextWrapping.Wrap,
			Margin = new Thickness(12.0, 8.0, 12.0, 0.0),
			Text = LookStatus()
		};
		FollowStatus();
		pg.Block(_seasonStatus);
	}

	// The Dark rest options. None of them is part of the restore point; they are kept across Normal.
	private void BuildRestSection(Pg pg, AppSettings s)
	{
		pg.Header("Dark rest");
		_restWallpaperRow = ToggleRow("appearance.restwallpaper", s.RestWallpaper, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.RestWallpaper = on; });
			if (SeasonalTheme.IsRest(SeasonalTheme.NormalizeId(SettingsStore.FastSnapshot.SeasonalActive)))
			{
				ApplySeason(SeasonalTheme.Rest, optionRefresh: true);
			}
		}, "Also set a calm, dark desktop wallpaper while Dark rest is on. Your own comes back with Light or Dark.");
		_restWallpaperRow.IsEnabled = !_seasonBusyUi;
		pg.Add(_restWallpaperRow);
		SeasonPreset? rest = SeasonalTheme.Find(SeasonalTheme.Rest);
		if (rest != null)
		{
			pg.Add(ActionRow("appearance.restpicture", delegate { ChooseSeasonPicture(rest); }, "Your own picture instead of the drawn scene", glyph: ""));
		}
		pg.Add(ToggleRow("appearance.restcalm", s.RestCalmMotion, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.RestCalmMotion = on; });
			DarkRest.Sync();
		}, "While Dark rest is on, animations are shorter and move less, like Motion: Reduced. Your Motion setting itself is not changed."));
		pg.Add(ToggleRow("appearance.restpointers", s.AlchemyCursorsSeasonal, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.AlchemyCursorsSeasonal = on; });
			RefreshPointerPreview();
			FollowPointerChange(PointerScheme.ReconcileAsync("rest-toggle"));
		}, "While Dark rest is on, the Alchemy pointers use their dark style. Pointers of another set stay as they are."));
		pg.Add(ToggleRow("appearance.restdim", s.RestDimTiles, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.RestDimTiles = on; });
			HostApp?.ApplySeasonalLive();
		}, "While Dark rest is on, Start tiles and the icons of the Start app list are dimmed a little so bright tile colours do not glare."));
		// Night light keeps its state in an undocumented value: Dark rest leaves it alone and links to its settings.
		pg.Add(LinkRow("appearance.nightlight", "Warmer colours in the evening (Windows)"));
		if (ShellLookLink.KnownFolderFound == true)
		{
			pg.Footnote("The Metro Tab browser extension follows Dark rest.");
		}
	}

	private void ChooseSeasonPicture(SeasonPreset p)
	{
		Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog
		{
			Title = "Choose a " + p.Name + " desktop picture",
			Filter = "Pictures (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp"
		};
		if (dlg.ShowDialog(this) != true)
		{
			return;
		}
		try
		{
			SeasonalArt.SetCustomPicture(p.Art, dlg.FileName);
		}
		catch (Exception ex)
		{
			if (_seasonStatus != null)
			{
				_seasonStatus.Text = "That picture could not be used: " + ex.Message;
				FollowStatus();
			}
			return;
		}
		RefreshSeasonPicture();
	}

	// After a picture change: when Dark rest is on with its wallpaper, put the new picture on the desktop.
	private void RefreshSeasonPicture()
	{
		RebuildSeasonTiles();
		string active = SeasonalTheme.NormalizeId(SettingsStore.FastSnapshot.SeasonalActive);
		if (active.Length > 0 && !_seasonBusyUi)
		{
			ApplySeason(active, optionRefresh: true);
		}
	}

	private void RebuildSeasonTiles()
	{
		if (_seasonTiles != null)
		{
			_seasonTiles.Children.Clear();
			string now = Looks.Now;
			foreach ((string id, string label, string tip) in Looks.Choices)
			{
				_seasonTiles.Children.Add(LookTile(id, label, tip, id == now));
			}
			_seasonTiles.IsHitTestVisible = !_seasonBusyUi;
			_seasonTiles.Opacity = _seasonBusyUi ? 0.6 : 1.0;
		}
		// The running change has already read this preference; it can be changed again once it finishes.
		if (_restWallpaperRow != null)
		{
			_restWallpaperRow.IsEnabled = !_seasonBusyUi;
		}
	}

	// A look as a small picture of it, its name underneath and a frame around the one that is on.
	private Button LookTile(string id, string label, string tip, bool selected)
	{
		Button tile = PictureTile(new LookPicture(id, _pal.AccentColor), label, tip, selected);
		tile.Click += delegate { ApplySeason(id); };
		return tile;
	}

	// A whole style as a small screen, with its name below.
	private Button StyleTile(ShellProfileDescriptor p, bool selected, Action click)
	{
		Button tile = PictureTile(new SceneView(Scene.OfStyle(p.Id, SettingsStore.FastSnapshot), 124.0, _pal.ToggleOnColor, Look.Premium ? 7.0 : 0.0), p.Name, p.Summary, selected);
		tile.Margin = new Thickness(0.0, 0.0, 12.0, 12.0);
		tile.Click += delegate { click(); };
		return tile;
	}

	private Button PictureTile(FrameworkElement picture, string label, string tip, bool selected)
	{
		Border frame = new Border
		{
			Child = picture,
			CornerRadius = Look.Premium ? new CornerRadius(10.0) : default,
			// constant thickness, so choosing one never moves its picture
			BorderThickness = new Thickness(2.0),
			Padding = new Thickness(1.0),
			BorderBrush = !selected ? Brushes.Transparent : DarkRest.Visuals ? DarkRestPalette.PcText : new SolidColorBrush(HubPalette.UntilContrast(_pal.AccentColor, _pal.CardColor, 3.0, darker: !_pal.Dark))
		};
		StackPanel all = new StackPanel();
		all.Children.Add(frame);
		all.Children.Add(new TextBlock
		{
			Text = label,
			FontFamily = selected ? SegoeUiSemibold : SegoeUi,
			FontSize = 12.0,
			Foreground = selected ? _pal.Ink : _pal.Ink2,
			HorizontalAlignment = HorizontalAlignment.Center,
			Margin = new Thickness(0.0, 5.0, 0.0, 0.0)
		});
		Button tile = new Button
		{
			Template = _pal.PlainTemplate,
			Style = BareButton,
			Content = all,
			Margin = new Thickness(0.0, 0.0, 12.0, 0.0),
			Cursor = Cursors.Hand,
			ToolTip = tip
		};
		tile.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "Metro81.Focus");
		AutomationProperties.SetName(tile, label);
		AutomationProperties.SetItemStatus(tile, selected ? "on" : "");
		return tile;
	}

	// QA: the Win8.1 wallpaper row as last built while it was unavailable (its opacity and the inks of its title and of
	// the sentence that explains it); null when it was not shown that way.
	internal (double Opacity, Color Title, Color Desc)? QaWallpaperRow { get; private set; }

	// QA: the look tiles (count, the accessible name of the selected one); the Appearance page is built for them when
	// the page shown last does not have them.
	internal (int Count, string Selected) QaSeasonTiles()
	{
		(int count, string selected, _) = QaSeasonTilesWithFrame();
		return (count, selected);
	}

	internal (int Count, string Selected, Color Frame) QaSeasonTilesWithFrame()
	{
		if (_seasonTiles == null || _seasonTilesGen != _buildGen)
		{
			BuildPageCore("appearance");
		}
		if (_seasonTiles == null)
		{
			return (-1, "", Colors.Transparent);
		}
		string selected = "";
		Color frame = Colors.Transparent;
		foreach (UIElement child in _seasonTiles.Children)
		{
			if (child is Button { Content: StackPanel { Children: [Border tile, ..] } } b && tile.BorderBrush is SolidColorBrush sb && sb.Color.A > 0)
			{
				selected = AutomationProperties.GetName(b);
				frame = sb.Color;
			}
		}
		return (_seasonTiles.Children.Count, selected, frame);
	}

	// Applies at once: every step is reversible, so there is no separate Apply button. optionRefresh: an option of the
	// preset that is on changed (its wallpaper option or picture); Windows light/dark is then left as it is.
	private async void ApplySeason(string id, bool optionRefresh = false)
	{
		if (_seasonBusyUi)
		{
			return;
		}
		_seasonBusyUi = true;
		// the journal keeps "Dark → Dark rest"; an undo (which runs this same path) adds no entry of its own
		string lookBefore = Looks.Now;
		bool journalThis = _journalSuppress == 0 && !optionRefresh;
		RebuildSeasonTiles();
		SeasonPreset? preset = SeasonalTheme.Find(id);
		if (_seasonStatus != null)
		{
			_seasonStatus.Text = preset != null ? "Applying " + preset.Name + "…" : "";
			FollowStatus();
		}
		bool wallpaperPrefBefore = SeasonalTheme.WantsWallpaper(SettingsStore.FastSnapshot, id);
		SeasonalResult result;
		try
		{
			result = await Looks.ApplyAsync(id, keepTheme: optionRefresh);
		}
		catch (Exception ex)
		{
			result = new SeasonalResult { Success = false, Message = "Could not change the look: " + ex.Message };
		}
		finally
		{
			_seasonBusyUi = false;
		}
		// The live refresh also re-skins this window when the look changed (the page is built again).
		HostApp?.ApplySeasonalLive();
		SyncRestSkin();
		ReskinShell();
		RebuildSeasonTiles();
		RefreshPointerPreview();
		FollowPointerChange(PointerScheme.Pending);
		string activeAfter = SeasonalTheme.NormalizeId(SettingsStore.FastSnapshot.SeasonalActive);
		if (result.Success && journalThis && !_closed)
		{
			JournalLook(lookBefore, Looks.Now);
		}
		if (result.Success && activeAfter.Length > 0 && SeasonalTheme.WantsWallpaper(SettingsStore.FastSnapshot, activeAfter) != wallpaperPrefBefore)
		{
			// The wallpaper preference changed while this ran (the change had already read it): apply it now.
			ApplySeason(activeAfter, optionRefresh: true);
			return;
		}
		SeasonalStatus status = SeasonalTheme.Describe();
		string name = preset?.Name ?? "";
		bool plain = result.Message == name + " is on." || result.Message == name + " is already on." || result.Message == "Normal look restored." || preset == null;
		string message;
		if (result.Success && plain)
		{
			message = LookStatus();
		}
		else if (result.Success && status.ActiveId.Length > 0)
		{
			message = result.Message + " " + SeasonalTheme.NormalRestoresText(status);
		}
		else
		{
			message = result.Message;
		}
		if (_seasonStatus != null)
		{
			_seasonStatus.Text = message;
			FollowStatus();
		}
	}

	private void ReskinShell()
	{
		try
		{
			TaskbarWindow.RaiseTaskbarColorChanged(invalidateWallpaper: false);
			Win81Window.RefreshAllAccents();
		}
		catch
		{
		}
	}

	// ===== Colour =====

	// One accent palette (Automatic first, then the 20 Metro colours) for Start and, unless frames keep their own, the
	// window frames; with frames: the 15 Windows 8.1 window-border colours for the frames only.
	private FrameworkElement AccentSwatches(bool frames)
	{
		StackPanel host = new StackPanel();
		host.Children.Add(new TextBlock
		{
			Text = frames ? "Window frames" : "Accent colour",
			FontFamily = SegoeUi,
			FontSize = 13.5,
			Foreground = _pal.Ink,
			Margin = new Thickness(0.0, 0.0, 0.0, 8.0)
		});
		WrapPanel wp = new WrapPanel();
		host.Children.Add(wp);
		List<(Button Button, Border Ring, string Key, TextBlock Check)> rings = new List<(Button, Border, string, TextBlock)>();
		List<(string Key, Brush Fill, string Tip, Color Ink)> entries = new List<(string, Brush, string, Color)>();
		if (!frames)
		{
			LinearGradientBrush auto = new LinearGradientBrush { StartPoint = new Point(0.0, 0.0), EndPoint = new Point(1.0, 1.0) };
			auto.GradientStops.Add(new GradientStop(Color.FromRgb(232, 17, 35), 0.0));
			auto.GradientStops.Add(new GradientStop(Color.FromRgb(232, 203, 76), 0.25));
			auto.GradientStops.Add(new GradientStop(Color.FromRgb(69, 192, 106), 0.5));
			auto.GradientStops.Add(new GradientStop(Color.FromRgb(93, 176, 239), 0.75));
			auto.GradientStops.Add(new GradientStop(Color.FromRgb(146, 150, 236), 1.0));
			auto.Freeze();
			entries.Add(("", auto, Look.Premium ? "Automatic (the launcher's own, or from the Start background you chose)" : "Automatic (from the Start background)", Colors.White));
		}
		foreach (string hex in frames ? AuthenticAccents : Palette)
		{
			Color c = HubPalette.ParseHex(hex, Colors.Gray);
			entries.Add((hex, HubPalette.Frozen(c), hex, ColorMath.ReadableInk(c)));
		}
		void Refresh()
		{
			AppSettings now = SettingsStore.Load();
			string cur = ((frames ? now.FrameAccentColor : now.StartAccentColor) ?? "").Trim();
			foreach ((Button _, Border ring, string key, TextBlock check) in rings)
			{
				bool sel = string.Equals(key, cur, StringComparison.OrdinalIgnoreCase);
				ring.BorderBrush = sel ? _pal.Ink : Brushes.Transparent;
				check.Visibility = sel ? Visibility.Visible : Visibility.Collapsed;
			}
		}
		foreach ((string key, Brush fill, string tip, Color ink) in entries)
		{
			string k = key;
			TextBlock check = new TextBlock
			{
				Text = "",
				FontFamily = Glyphs,
				FontSize = 11.0,
				Foreground = HubPalette.Frozen(ink),
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
				Visibility = Visibility.Collapsed
			};
			Border sw = new Border { Width = 20.0, Height = 20.0, Background = fill, Child = check, CornerRadius = Look.Premium ? new CornerRadius(10.0) : default };
			Border ring = new Border
			{
				CornerRadius = Look.Premium ? new CornerRadius(12.0) : default,
				BorderThickness = new Thickness(2.0),
				BorderBrush = Brushes.Transparent,
				Child = sw
			};
			Button b = new Button
			{
				Template = _pal.PlainTemplate,
				Style = BareButton,
				Content = ring,
				Width = 24.0,
				Height = 24.0,
				Margin = new Thickness(0.0, 0.0, 4.0, 4.0),
				Cursor = Cursors.Hand,
				ToolTip = tip
			};
			b.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "Metro81.Focus");
			AutomationProperties.SetName(b, (frames ? "Frame colour " : "Accent colour ") + (k.Length == 0 ? "Automatic" : k));
			b.Click += delegate
			{
				SettingsStore.Update(delegate(AppSettings x)
				{
					if (frames)
					{
						x.FrameAccentColor = k;
					}
					else
					{
						x.StartAccentColor = k;
					}
				});
				AfterAccentChange();
				Refresh();
			};
			rings.Add((b, ring, k, check));
			wp.Children.Add(b);
		}
		Refresh();
		return host;
	}

	private void AfterAccentChange()
	{
		try
		{
			DesktopComposition.RefreshAccent();
		}
		catch
		{
		}
		ReskinShell();
		DesktopFrame.Follow();
		RebuildCompTiles();
		RefreshCompStatus();
		base.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)SyncRestSkin);
	}

	// ===== Pictures =====

	// Windows' own setting. Fill keeps the picture's proportions and leaves no edge bare; Stretch distorts it, Fit and Centre
	// can leave black bands (which then show around the floating bar).
	private FrameworkElement? PictureFitRow()
	{
		string[] opts = { "Fill the screen", "Fit", "Stretch", "Centre", "Tile", "Span all screens" };
		int[] vals = { 4, 3, 2, 0, 1, 5 };
		int now = SettingsStore.ReadOnlyDiagnostics ? 4 : GlassBack.WallpaperPosition();
		if (now < 0)
		{
			return null;
		}
		return ChoiceRow("appearance.picturefit", opts, Math.Max(0, Array.IndexOf(vals, now)), delegate(int i)
		{
			if (!SettingsStore.ReadOnlyDiagnostics)
			{
				int v = vals[i];
				Task.Run(() =>
				{
					DesktopWallpaperApi.SetPosition(v);
					Dispatcher.BeginInvoke((Action)TaskbarWindow.RaiseTaskbarColorChanged);
				});
			}
		}, "Fill keeps the picture's proportions and covers the whole screen. Stretch changes its proportions. Fit and Centre can leave black bands.");
	}

	private FrameworkElement? Win81WallpaperRow(AppSettings s)
	{
		if (!WallpaperModule.AssetAvailable)
		{
			return null;
		}
		// While the seasonal wallpaper is on, the Win8.1 wallpaper snapshot would capture the seasonal picture.
		bool seasonalOwnsWallpaper = SeasonalTheme.OwnsDesktopWallpaper;
		string help = seasonalOwnsWallpaper ? "Unavailable while the picture of Dark rest is on: choose Light or Dark under Look first." : "Sets the desktop picture of Windows 8.1. It can be put back.";
		FrameworkElement row = null!;
		row = ToggleRow("appearance.wallpaper81", s.Win81Wallpaper, delegate(bool on)
		{
			if (SeasonalTheme.OwnsDesktopWallpaper)
			{
				Logger.Log("Win8.1 wallpaper unavailable while the seasonal wallpaper is on");
				return;
			}
			row.IsEnabled = false;
			System.Threading.Tasks.Task.Run(delegate
			{
				bool done = false;
				try
				{
					done = on ? WallpaperModule.Apply() : WallpaperModule.Revert();
				}
				catch (Exception ex)
				{
					Logger.Log("Win8.1 wallpaper: " + ex.Message);
				}
				if (done)
				{
					SettingsStore.Update(delegate(AppSettings x) { x.Win81Wallpaper = on; });
				}
				Dispatcher.BeginInvoke((Action)delegate
				{
					row.IsEnabled = true;
					if (!done && Descendants<ToggleButton>(row).FirstOrDefault() is { } box)
					{
						SetQuiet(box, !on);
					}
				});
			});
		}, secondary: seasonalOwnsWallpaper ? "Unavailable while Dark rest is on" : null, help: help);
		if (seasonalOwnsWallpaper)
		{
			row.IsEnabled = false;
			TextBlock? title = Descendants<TextBlock>(row).FirstOrDefault();
			TextBlock? desc = row is Grid g ? FindSecondary(g) : null;
			if (DarkRest.Visuals)
			{
				// On the black page a half-transparent row would put its explanation below 3:1: the row keeps full opacity
				// and its title takes the hint ink.
				if (title != null)
				{
					title.Foreground = DarkRestPalette.Hint;
				}
			}
			else
			{
				row.Opacity = 0.5;
			}
			QaWallpaperRow = (row.Opacity, (title?.Foreground as SolidColorBrush)?.Color ?? Colors.Transparent, (desc?.Foreground as SolidColorBrush)?.Color ?? Colors.Transparent);
		}
		return row;
	}

	// Lock screen: a preview of the chosen picture (decoded at its display size off the UI thread), the preset pictures
	// and Browse; Windows' own page for everything else.
	private FrameworkElement LockScreenRow()
	{
		StackPanel host = new StackPanel();
		Grid head = new Grid();
		head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
		head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		head.Children.Add(new TextBlock
		{
			Text = HubCatalog.Title("appearance.lockscreen"),
			FontFamily = SegoeUi,
			FontSize = 13.5,
			Foreground = _pal.Ink,
			VerticalAlignment = VerticalAlignment.Center
		});
		StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal };
		Border preview = new Border
		{
			Width = 160.0,
			Height = 90.0,
			HorizontalAlignment = HorizontalAlignment.Left,
			BorderBrush = _pal.CardBorder,
			BorderThickness = new Thickness(1.0),
			Background = _pal.Field,
			Margin = new Thickness(0.0, 8.0, 0.0, 8.0)
		};
		void SetPreview(string path)
		{
			int px = DevicePixels(158.0);
			ReadAsync(() => Thumb(path, px), delegate(BitmapSource? bmp)
			{
				if (bmp != null)
				{
					preview.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
				}
			});
		}
		buttons.Children.Add(HubButton("Browse…", delegate
		{
			Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog
			{
				Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp",
				Title = "Choose a lock screen picture"
			};
			if (dlg.ShowDialog(this) == true)
			{
				SetPreview(dlg.FileName);
				ApplyLockScreen(dlg.FileName);
			}
		}));
		Grid.SetColumn(buttons, 1);
		head.Children.Add(buttons);
		host.Children.Add(head);
		host.Children.Add(preview);
		WrapPanel thumbs = new WrapPanel();
		List<string> presets;
		try
		{
			presets = Wallpapers.Presets();
		}
		catch
		{
			presets = new List<string>();
		}
		if (presets.Count > 0)
		{
			SetPreview(presets[0]);
		}
		int tpx = DevicePixels(70.0);
		foreach (string wp in presets.Take(12))
		{
			string path = wp;
			Border face = new Border { Width = 72.0, Height = 45.0, BorderBrush = _pal.CardBorder, BorderThickness = new Thickness(1.0), Background = _pal.Field };
			Button b = new Button
			{
				Template = _pal.PlainTemplate,
				Style = BareButton,
				Content = face,
				Margin = new Thickness(0.0, 0.0, 6.0, 6.0),
				Cursor = Cursors.Hand,
				ToolTip = Path.GetFileNameWithoutExtension(wp)
			};
			b.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "Metro81.Focus");
			AutomationProperties.SetName(b, "Lock screen picture " + Path.GetFileNameWithoutExtension(wp));
			b.Click += delegate
			{
				SetPreview(path);
				ApplyLockScreen(path);
			};
			ReadAsync(() => Thumb(path, tpx), delegate(BitmapSource? bmp)
			{
				if (bmp != null)
				{
					face.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
				}
			});
			thumbs.Children.Add(b);
		}
		host.Children.Add(thumbs);
		FrameworkElement? more = LinkRow("appearance.lockscreen", null, null, "Lock screen settings");
		if (more != null)
		{
			more.Margin = new Thickness(-12.0, 4.0, -12.0, -12.0);
			host.Children.Add(more);
		}
		return CustomRow("appearance.lockscreen", host);
	}

	private async void ApplyLockScreen(string path)
	{
		try
		{
			await SettingsWorld.Current.SetLockScreenAsync(path);
			Logger.Log("Lock screen set: " + path);
		}
		catch (Exception ex)
		{
			Logger.Log("Lock screen set failed (" + ex.Message + "); routing to native.");
			SettingsLink.Open(LinkSpec.Page("ms-settings:lockscreen"), _caps);
		}
	}

	// Device pixels for a DIP width on this window's monitor.
	private int DevicePixels(double dip)
	{
		double k = 1.0;
		try
		{
			k = VisualTreeHelper.GetDpi(this).DpiScaleX;
		}
		catch
		{
		}
		return Math.Max(16, (int)Math.Ceiling(dip * k));
	}

	// A picture decoded at the given width (thread-safe: frozen), or null.
	internal static BitmapSource? Thumb(string path, int width)
	{
		try
		{
			BitmapImage bmp = new BitmapImage();
			bmp.BeginInit();
			bmp.UriSource = new Uri(path);
			bmp.CacheOption = BitmapCacheOption.OnLoad;
			bmp.DecodePixelWidth = width;
			bmp.EndInit();
			bmp.Freeze();
			return bmp;
		}
		catch
		{
			return null;
		}
	}

	// ===== Pointers (drill-in) =====

	private ScrollViewer PointersPage()
	{
		Pg pg = new Pg(this, "appearance/pointers");
		BuildPointerSection(pg, SettingsStore.FastSnapshot);
		pg.Header("More");
		pg.Add(LinkRow("mouse.size"));
		pg.Add(LinkRow("mouse.properties"));
		return pg.Done();
	}

	private TextBlock? _pointerStatus;

	private WrapPanel? _pointerPreview;

	// Preview frames of this window only; dropped when the window closes, so a closed PC Settings keeps no images.
	private readonly Dictionary<string, BitmapSource> _pointerPreviewCache = new Dictionary<string, BitmapSource>(StringComparer.Ordinal);

	private static readonly string[] PointerRoleNames = new string[17]
	{
		"Normal select", "Help select", "Working in background", "Busy", "Precision select", "Text select", "Handwriting", "Unavailable",
		"Vertical resize", "Horizontal resize", "Diagonal resize 1", "Diagonal resize 2", "Move", "Alternate select", "Link select",
		"Location select", "Person select"
	};

	// One choice for every pointer role: Windows' own, the Windows 8.1 set or the Alchemy set in a tone. Every choice
	// applies at once and Windows default always brings back the user's own pointers.
	private void BuildPointerSection(Pg pg, AppSettings s)
	{
		pg.Header("Pointers");
		ComboBox? combo = null;
		(string Id, string Label)[] choices = PointerScheme.Choices();
		string chosen = PointerScheme.Choice(s);
		if (choices.All(c => c.Id != chosen))
		{
			choices = choices.Append((chosen, PointerSets.NameOf(chosen))).ToArray();   // its folder is gone, its pointers are still in use
		}
		FrameworkElement row = ChoiceRow("pointers.scheme", choices.Select(c => c.Label).ToArray(), Array.FindIndex(choices, c => c.Id == chosen), async delegate(int i)
		{
			try
			{
				SettingsStore.Update(delegate(AppSettings x) { PointerScheme.SetChoice(x, choices[i].Id); });
				if (_pointerStatus != null)
				{
					_pointerStatus.Text = i >= 2 ? "Preparing the pointers…" : "Changing pointers…";
				}
				if (combo != null)
				{
					combo.IsEnabled = false;
				}
				RefreshPointerPreview();
				PointerResult r = await PointerScheme.ApplyAsync("settings");
				RefreshPointerStatus(r);
			}
			catch (Exception ex)
			{
				Logger.Log("Pointers: settings change failed: " + ex.Message);
				RefreshPointerStatus(null);
			}
			finally
			{
				if (combo != null)
				{
					combo.IsEnabled = true;
				}
			}
		}, "Alchemy pointers replace every Windows pointer, including animated busy and working pointers. While Dark rest is on they use the dark style. The macOS style set is black with a white edge, in every mode. A set of your own is offered here too: put its folder, with the .cur and .ani files, into the pointers folder. Windows default puts back exactly the pointers you had before.", width: 240.0);
		combo = Descendants<ComboBox>(row).FirstOrDefault();
		pg.Add(row);
		string[] sizeLabels = { "Automatic, by the screen", "Small", "Medium", "Large", "Extra large" };
		pg.Add(ChoiceRow("pointers.size", sizeLabels, Math.Max(0, Array.IndexOf(PointerSize.Ids, s.PointerSize)), async delegate(int i)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.PointerSize = PointerSize.Ids[i]; });
			_pointerPreviewCache.Clear();
			RefreshPointerPreview();
			try
			{
				RefreshPointerStatus(await PointerScheme.ApplyAsync("size"));
			}
			catch (Exception ex)
			{
				Logger.Log("Pointers: size change failed: " + ex.Message);
				RefreshPointerStatus(null);
			}
		}, "Automatic goes by the resolution and scaling of the main screen and follows when they change. Windows default keeps the size set in Windows, and so does every style when a size was chosen there.", width: 200.0));
		pg.Add(ButtonRow("pointers.folder", "Open folder", PointerSets.OpenFolder, "Put the folder of a pointer set here to choose it above"));
		StackPanel body = new StackPanel();
		// Two even rows of nine and eight tiles.
		_pointerPreview = new WrapPanel { MaxWidth = 9 * 50.0, HorizontalAlignment = HorizontalAlignment.Left };
		body.Children.Add(_pointerPreview);
		_pointerStatus = new TextBlock
		{
			Foreground = _pal.Ink2,
			FontFamily = SegoeUi,
			FontSize = 12.0,
			TextWrapping = TextWrapping.Wrap,
			Margin = new Thickness(0.0, 4.0, 0.0, 0.0)
		};
		body.Children.Add(_pointerStatus);
		pg.Add(CustomRow(null, body));
		FollowPointerEvents(_pointerStatus);
		RefreshPointerPreview();
		RefreshPointerStatus(null);
	}

	// While the section is on screen: a light/dark flip redraws the preview in the other tone (Alchemy auto follows
	// it), and every finished pointer change, wherever it started, updates the status line.
	private void FollowPointerEvents(FrameworkElement section)
	{
		bool subscribed = false;
		void OnTheme(object? sender, EventArgs e)
		{
			base.Dispatcher.BeginInvoke((Action)delegate
			{
				if (_pointerStatus == section)
				{
					RefreshPointerPreview();
					RefreshPointerStatus(null);
				}
			});
		}
		void OnPointerState()
		{
			base.Dispatcher.BeginInvoke((Action)delegate
			{
				if (_pointerStatus == section)
				{
					RefreshPointerStatus(null);
				}
			});
		}
		section.Loaded += delegate
		{
			if (!subscribed)
			{
				subscribed = true;
				ShellTheme.Changed += OnTheme;
				PointerScheme.StateChanged += OnPointerState;
			}
		};
		section.Unloaded += delegate
		{
			if (subscribed)
			{
				subscribed = false;
				ShellTheme.Changed -= OnTheme;
				PointerScheme.StateChanged -= OnPointerState;
			}
		};
	}

	private void RefreshPointerStatus(PointerResult? r)
	{
		if (_pointerStatus == null)
		{
			return;
		}
		PointerStatus status = PointerScheme.Describe();
		_pointerStatus.Text = (r != null && (!r.Success || r.ShowsAfterSignIn) && !status.Busy) ? r.Message : PointerScheme.StatusText(status);
	}

	// Shows the status once a change started elsewhere (a season, the seasonal toggle) has finished.
	private async void FollowPointerChange(Task? change)
	{
		try
		{
			if (change != null && !change.IsCompleted)
			{
				if (_pointerStatus != null)
				{
					_pointerStatus.Text = PointerScheme.StatusText(PointerScheme.Describe());
				}
				await change;
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Pointers: follow-up failed: " + ex.Message);
		}
		RefreshPointerStatus(null);
	}

	// The 17 pointers of the palette the setting shows now, drawn in memory (no files). Hidden unless Alchemy is chosen.
	private void RefreshPointerPreview()
	{
		WrapPanel? host = _pointerPreview;
		if (host == null)
		{
			return;
		}
		host.Children.Clear();
		AppSettings s = SettingsStore.FastSnapshot;
		string paletteId = AlchemyPalettes.Resolve(s.AlchemyCursors, ShellTheme.IsDark, s.SeasonalActive, s.AlchemyCursorsSeasonal);
		AlchemyPalette palette = AlchemyPalettes.Find(paletteId);
		host.Visibility = palette == null ? Visibility.Collapsed : Visibility.Visible;
		if (palette == null)
		{
			return;
		}
		int px = PointerPreviewSize();
		for (int i = 0; i < AlchemyCursorArt.Roles.Length; i++)
		{
			host.Children.Add(PointerTile(AlchemyCursorArt.Roles[i], PointerRoleNames[i], palette, px));
		}
	}

	private int PointerPreviewSize()
	{
		double scale = 1.0;
		try
		{
			scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
		}
		catch
		{
		}
		double want = 32.0 * scale;
		return AlchemyCursorArt.Sizes.OrderBy((int v) => Math.Abs(v - want)).First();
	}

	private const int PointerStill = 6;   // the picture a moving pointer rests on

	private BitmapSource PointerFrame(CursorRole role, AlchemyPalette palette, int px, int frame)
	{
		string key = palette.Id + "|" + role + "|" + px + "|" + frame;
		if (_pointerPreviewCache.TryGetValue(key, out BitmapSource? hit))
		{
			return hit;
		}
		if (_pointerPreviewCache.Count > 200)
		{
			_pointerPreviewCache.Clear();
		}
		BitmapSource Keep(int n, byte[] bgra)
		{
			BitmapSource bmp = BitmapSource.Create(px, px, 96.0, 96.0, PixelFormats.Bgra32, null, bgra, px * 4);
			bmp.Freeze();
			_pointerPreviewCache[palette.Id + "|" + role + "|" + px + "|" + n] = bmp;
			return bmp;
		}
		if (PointerSets.IsSet(palette.Id))
		{
			// The still picture alone is quick; a moving pointer's other pictures are read together when the mouse comes.
			List<CurFrame> read = PointerSets.Preview(palette.Id, role, px, frame == PointerStill ? 1 : AlchemyCursorArt.AnimFrames);
			for (int i = 0; i < read.Count; i++)
			{
				Keep(read.Count == 1 ? frame : i, read[i].Bgra);
			}
			return _pointerPreviewCache[key];
		}
		int drawn = (int)Math.Round(px * PointerSize.Share(palette.Id));
		return Keep(frame, PointerSets.InCorner(new CurFrame(drawn, 0, 0, AlchemyCursorArt.RenderBgra(role, palette, drawn, frame)), px).Bgra);
	}

	private FrameworkElement PointerTile(CursorRole role, string name, AlchemyPalette palette, int px)
	{
		const int still = PointerStill;
		Image img = new Image
		{
			Width = 32.0,
			Height = 32.0,
			Stretch = Stretch.Uniform,
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			Source = PointerFrame(role, palette, px, still)
		};
		RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
		Border tile = new Border
		{
			Width = 44.0,
			Height = 44.0,
			BorderThickness = new Thickness(1.0),
			Background = palette.Tone == AlchemyPalettes.Dark ? HubPalette.Frozen(Color.FromRgb(0x1E, 0x1E, 0x1E)) : HubPalette.Frozen(Color.FromRgb(0xF3, 0xF3, 0xF3)),
			Margin = new Thickness(0.0, 0.0, 6.0, 6.0),
			ToolTip = name,
			Child = img
		};
		tile.SetResourceReference(Border.BorderBrushProperty, "Metro81.Border");
		AutomationProperties.SetName(tile, name);
		if (AlchemyCursorArt.IsAnimated(role))
		{
			// Animates only while hovered; the timer stops on leave and unload, so an open page costs nothing.
			DispatcherTimer? timer = null;
			int frame = still;
			void Stop()
			{
				timer?.Stop();
				timer = null;
				frame = still;
				img.Source = PointerFrame(role, palette, px, still);
			}
			tile.MouseEnter += delegate
			{
				if (timer != null)
				{
					return;
				}
				timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33.0) };
				timer.Tick += delegate
				{
					frame = (frame + 1) % AlchemyCursorArt.AnimFrames;
					img.Source = PointerFrame(role, palette, px, frame);
				};
				timer.Start();
			};
			tile.MouseLeave += delegate { Stop(); };
			tile.Unloaded += delegate { Stop(); };
		}
		return tile;
	}

	// QA: the Pointers page, and the Look section with the pointers, rendered offscreen.
	internal void QaRenderPointers(string outPath, double w = 900.0)
	{
		SyncRestSkin();
		Pg pg = new Pg(this, "appearance/pointers");
		BuildPointerSection(pg, SettingsStore.FastSnapshot);
		QaRenderDetached(pg.Done(), outPath, w);
	}

	internal void QaRenderAppearance(string outPath, double w = 900.0)
	{
		SyncRestSkin();
		QaRenderDetached(AppearancePage(), outPath, w);
	}

	private void QaRenderDetached(ScrollViewer page, string outPath, double w)
	{
		QaPrepareDetached(page);
		QaWaitReads();
		page.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
		page.Width = w;
		page.Measure(new Size(w, double.PositiveInfinity));
		double h = Math.Min(8000.0, Math.Max(200.0, page.DesiredSize.Height));
		page.Arrange(new Rect(0.0, 0.0, w, h));
		page.UpdateLayout();
		SavePng(page, (int)w, (int)h, outPath);
	}

	// ===== Window frames (the Desktop composition page, compacted) =====

	private string _compSel = "";

	private WrapPanel? _compTiles;

	private StackPanel? _compStatus;

	private string _compStatusSignature = "";

	private DispatcherTimer? _compStatusTimer;

	private DispatcherTimer? _blurDebounce;

	private ScrollViewer FramesPage()
	{
		_compSel = CompositionProfiles.Resolve(DesktopComposition.Mode).Id;
		AppSettings s = SettingsStore.Load();
		Pg pg = new Pg(this, "appearance/frames");
		pg.Header("Mode");
		StackPanel mode = new StackPanel();
		_compTiles = new WrapPanel();
		mode.Children.Add(_compTiles);
		RebuildCompTiles();
		WrapPanel actions = new WrapPanel { Margin = new Thickness(0.0, 10.0, 0.0, 0.0) };
		void AddAction(string text, bool primary, Action act)
		{
			Button b = HubButton(text, delegate
			{
				act();
				AfterCompChange();
			}, accent: primary);
			b.Margin = new Thickness(0.0, 0.0, 8.0, 6.0);
			actions.Children.Add(b);
		}
		AddAction("Apply", primary: true, delegate { DesktopComposition.SetMode(_compSel); });
		AddAction("Preview (10 s)", primary: false, delegate { DesktopComposition.PreviewMode(_compSel, 10); });
		AddAction("Restore previous", primary: false, delegate
		{
			DesktopComposition.RestorePrevious();
			_compSel = CompositionProfiles.Resolve(DesktopComposition.Mode).Id;
		});
		AddAction("Windows default", primary: false, delegate
		{
			DesktopComposition.RestoreWindowsDefault();
			_compSel = "native";
		});
		AddAction("Reset", primary: false, delegate
		{
			DesktopComposition.Reset();
			_compSel = "native";
		});
		mode.Children.Add(actions);
		pg.Add(CustomRow("frames.mode", mode));
		pg.Footnote("Uses the modern Windows DWM as the backend: no system files are replaced, and every mode can be undone.");
		if (OtherFrames.Possible)
		{
			pg.Header("Windows of other programs");
			FrameworkElement? not = null;
			pg.Add(ToggleRow("frames.others", s.OtherFrames == OtherFrames.StyleId, delegate(bool v)
			{
				SettingsStore.Update(delegate(AppSettings x) { x.OtherFrames = v ? OtherFrames.StyleId : ""; });
				OtherFrames.Follow();
				if (not != null)
				{
					not.IsEnabled = v;
				}
			}, "Windows draws these title bars as always and is only told which colours, corners and material to use. Off: every window is as it was, at once. A program that draws its own title bar keeps it.", secondary: "Their title bars and edges follow the style: glass on a Mac, square in Windows 8.1, clear in Windows 7"));
			pg.Add(not = ButtonRow("frames.leave", "Choose...", LeaveMenu, "For a program whose title bar should stay as it is"));
			not.IsEnabled = s.OtherFrames == OtherFrames.StyleId;
		}
		pg.Header("Desktop");
		pg.Add(ToggleRow("frames.desktop", s.DesktopFrame == DesktopFrame.StyleId, delegate(bool v)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.DesktopFrame = v ? DesktopFrame.StyleId : ""; });
			DesktopFrame.Follow();
		}, "The frame you pull open over the desktop to choose icons. Older programs mark text and links with the same two colours of Windows, so they follow too. Off: what was there comes back at once."));
		pg.Header("Options");
		pg.Add(ChoiceRow("frames.buttons", new[] { "At the right", "At the left" }, s.MacButtons == "Left" ? 1 : 0, delegate(int i)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.MacButtons = i == 1 ? "Left" : "Right"; });
			WindowButtons.SideChanged();
		}, "The three round buttons of the launcher's own windows."));
		string[] sizes = { "Small", "Medium", "Large" };
		pg.Add(SegmentedRow("frames.buttonsize", sizes, Math.Max(0, Array.IndexOf(sizes, s.MacButtonSize)), delegate(int i)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.MacButtonSize = sizes[i]; });
			WindowButtons.SideChanged();
		}, "Small is what a Mac has. The larger ones, and the room around them, are easier to hit."));
		pg.Add(ToggleRow("frames.transparency", s.DeskCompTransparency, delegate(bool v)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.DeskCompTransparency = v; });
			ReskinShell();
			RefreshCompStatus();
		}, "Translucent glass tints on the launcher's own surfaces."));
		pg.Add(ToggleRow("frames.shadows", s.DeskCompShadows, delegate(bool v)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.DeskCompShadows = v; });
			Win81Window.RefreshAllShadows();
			RefreshCompStatus();
		}, "The soft shadow of the launcher's own windows, panels and menus."));
		pg.Add(ToggleRow("frames.optimize", s.DeskCompOptimizePerf, delegate(bool v)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.DeskCompOptimizePerf = v; });
			if (v)
			{
				Motion.Mode = MotionMode.Reduced;
			}
			else if (MacTokens.NewNow)
			{
				Motion.Mode = Motion.Parse(SettingsStore.Peek().MotionMode);   // (it stayed without until the next start)
			}
			RefreshCompStatus();
		}, "Reduce animations and heavy effects."));
		pg.Add(SliderRow("frames.blur", 0.0, 100.0, s.DeskCompBlur, delegate(int v)
		{
			// one durable write and one reskin 250 ms after the last change, not one per tick of a drag
			_blurDebounce ??= NewBlurDebounce();
			_blurDebounce.Tag = v;
			_blurDebounce.Stop();
			_blurDebounce.Start();
		}, (int v) => v + "%", "Clear", "Tinted", "The opacity of the shell's tint (the blur intensity of glass surfaces)."));
		pg.Add(ToggleRow("frames.caption", s.Win81LightCaption, delegate(bool v)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.Win81LightCaption = v; });
			Win81Window.RefreshAllAccents();
		}, "The launcher's own windows get a white title bar with dark signs, as Windows 8.1 came. Off: the bar has the accent colour."));
		pg.Header("More");
		pg.Add(DrillRow("launcher.diagnostics", null, delegate { Navigate("launcher/diagnostics", null, push: true); }, "Composition status and frame timing"));
		return pg.Done();
	}

	// The programs that are open with a title bar of Windows, and those left alone already.
	private void LeaveMenu()
	{
		ContextMenu m = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"] };
		TaskbarContextMenu.ApplyTheme(m);
		List<string> left = SettingsStore.FastSnapshot.OtherFramesNot.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
		foreach (string name in OtherFrames.Programs().Union(left, StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
		{
			MenuItem i = TaskbarContextMenu.Leaf(Path.GetFileNameWithoutExtension(name), delegate
			{
				if (left.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)) == 0)
				{
					left.Add(name);
				}
				SettingsStore.Update(delegate(AppSettings x) { x.OtherFramesNot = string.Join(';', left); });
				OtherFrames.Follow();
			});
			i.IsChecked = left.Contains(name, StringComparer.OrdinalIgnoreCase);
			m.Items.Add(i);
		}
		if (m.Items.Count == 0)
		{
			m.Items.Add(new MenuItem { Header = "No such program is open now", IsEnabled = false });
		}
		m.IsOpen = true;
	}

	private DispatcherTimer NewBlurDebounce()
	{
		DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Background, base.Dispatcher) { Interval = TimeSpan.FromMilliseconds(250.0) };
		t.Tick += delegate
		{
			t.Stop();
			if (t.Tag is int v)
			{
				SettingsStore.Update(delegate(AppSettings x) { x.DeskCompBlur = v; });
				ReskinShell();
			}
		};
		return t;
	}

	private void RebuildCompTiles()
	{
		if (_compTiles == null)
		{
			return;
		}
		_compTiles.Children.Clear();
		char[] glyphs = new char[4] { '', '', '', '' };
		int gi = 0;
		foreach ((string label, string mid) in CompositionProfiles.MenuModes)
		{
			bool sel = string.Equals(mid, _compSel, StringComparison.OrdinalIgnoreCase);
			string id = mid;
			_compTiles.Children.Add(ModeTile(label, glyphs[gi % 4], sel, delegate
			{
				_compSel = id;
				RebuildCompTiles();
			}));
			gi++;
		}
	}

	// The caption strip of the look and mode tiles: the accent tone, darkened until the white caption reads at 4.5:1.
	internal static Color TileStripColor() => HubPalette.UntilContrast(SettingsPane.AccentToneColor(0.5), Colors.White, 4.5, darker: true);

	// The short caption of a mode or profile tile ("Windows 7 Aero (Authentic)" -> "7 Aero"); the full name is the tile's
	// tooltip and accessible name.
	internal static string ShortTileName(string label)
	{
		switch (label)
		{
		case "Windows Native":
			return "Native";
		case "Windows 7 Aero (Authentic)":
			return "7 Aero";
		case "Windows 8.1 (Authentic)":
			return "8.1";
		case "Alchemy Enhanced":
			return "Alchemy";
		}
		string s = label.Replace(" (Authentic)", "", StringComparison.Ordinal);
		return s.StartsWith("Windows ", StringComparison.Ordinal) ? s.Substring(8) : s;
	}

	// A 136x64 mode tile (composition modes, experience profiles): accent tone fill, glyph and a short caption.
	private Button ModeTile(string label, char glyph, bool selected, Action onClick, string? caption = null)
	{
		Grid g = new Grid
		{
			Width = 132.0,
			Height = 60.0,
			// the selected tile is the lighter one (with the frame); its name is on the 4.5:1 strip below the glyph
			Background = new SolidColorBrush(SettingsPane.AccentToneColor(selected ? 0.46 : 0.32))
		};
		g.Children.Add(new TextBlock
		{
			Text = glyph.ToString(),
			FontFamily = Glyphs,
			FontSize = 20.0,
			Foreground = Brushes.White,
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(0.0, 0.0, 0.0, 16.0)
		});
		g.Children.Add(new Border
		{
			Height = 20.0,
			VerticalAlignment = VerticalAlignment.Bottom,
			Background = new SolidColorBrush(TileStripColor()),
			Child = new TextBlock
			{
				Text = caption ?? ShortTileName(label),
				Foreground = Brushes.White,
				FontFamily = SegoeUi,
				FontSize = 11.0,
				TextTrimming = TextTrimming.CharacterEllipsis,
				VerticalAlignment = VerticalAlignment.Center,
				HorizontalAlignment = HorizontalAlignment.Center
			}
		});
		Border frame = new Border
		{
			Child = g,
			BorderThickness = new Thickness(2.0),
			BorderBrush = selected ? (DarkRest.Visuals ? DarkRestPalette.Ink : _pal.Ink) : Brushes.Transparent
		};
		Button b = new Button
		{
			Template = _pal.PlainTemplate,
			Style = BareButton,
			Content = frame,
			Width = 136.0,
			Height = 64.0,
			Margin = new Thickness(0.0, 0.0, 8.0, 8.0),
			Cursor = Cursors.Hand,
			ToolTip = label
		};
		b.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "Metro81.Focus");
		AutomationProperties.SetName(b, (caption ?? label) + (selected ? " (selected)" : ""));
		b.Click += delegate { onClick(); };
		return b;
	}

	private void AfterCompChange()
	{
		RebuildCompTiles();
		RefreshCompStatus();
	}

	private void StartCompStatusTimer()
	{
		try
		{
			_compStatusTimer?.Stop();
			DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.0) };
			_compStatusTimer = timer;
			timer.Tick += delegate
			{
				if (_compStatus == null || !_compStatus.IsVisible)
				{
					timer.Stop();   // ticks only while the status is on screen; IsVisibleChanged starts it again
					return;
				}
				RefreshCompStatus();
			};
			StackPanel? status = _compStatus;
			if (status != null)
			{
				status.IsVisibleChanged -= OnCompStatusVisibleChanged;
				status.IsVisibleChanged += OnCompStatusVisibleChanged;
			}
			if (status != null && status.IsVisible)
			{
				timer.Start();
			}
		}
		catch
		{
		}
	}

	// The status ticks only while it is shown: a page switched away from or a closed window stops its timer.
	private void OnCompStatusVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
	{
		if (!ReferenceEquals(sender, _compStatus))
		{
			((UIElement)sender).IsVisibleChanged -= OnCompStatusVisibleChanged;
			return;
		}
		DispatcherTimer? timer = _compStatusTimer;
		if (timer == null)
		{
			return;
		}
		if ((bool)e.NewValue)
		{
			timer.Start();
		}
		else
		{
			timer.Stop();
		}
	}

	private void RefreshCompStatus()
	{
		if (_compStatus == null)
		{
			return;
		}
		try
		{
			CompositionStatus st = DesktopComposition.DescribeStatus();
			string unsupported = st.Unsupported == null ? "" : string.Join("\u001f", st.Unsupported);
			string signature = string.Join("\u001e", new[]
			{
				st.ModeName ?? "", st.Transparency.ToString(), st.Shadows.ToString(), st.Animations.ToString(), st.Backend ?? "",
				st.DwmBlurGlassPolicy ?? "", st.DwmBlurGlassState ?? "", st.Status ?? "", st.RestoreAvailable.ToString(), unsupported
			});
			if (string.Equals(_compStatusSignature, signature, StringComparison.Ordinal))
			{
				return;
			}
			_compStatusSignature = signature;
			_compStatus.Children.Clear();
			void Line(string label, string? value)
			{
				Grid g = new Grid { Margin = new Thickness(0.0, 2.0, 0.0, 2.0) };
				g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150.0) });
				g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
				g.Children.Add(new TextBlock { Text = label, Foreground = _pal.Ink2, FontFamily = SegoeUi, FontSize = 12.0 });
				TextBlock v = new TextBlock { Text = value ?? "", Foreground = _pal.Ink, FontFamily = SegoeUiSemibold, FontSize = 12.0, TextWrapping = TextWrapping.Wrap };
				Grid.SetColumn(v, 1);
				g.Children.Add(v);
				_compStatus.Children.Add(g);
			}
			Line("Composition mode", st.ModeName);
			Line("Transparency", st.Transparency ? "Enabled" : "Off");
			Line("Shadows", st.Shadows ? "Enabled" : "Off");
			Line("Animations", st.Animations ? "Enabled" : "Off");
			Line("Backend", st.Backend);
			Line("Status", st.Status);
			Line("Restore available", st.RestoreAvailable ? "Yes" : "No");
			if (st.Unsupported != null && st.Unsupported.Count > 0)
			{
				_compStatus.Children.Add(new TextBlock
				{
					Text = "Not reproducible on other apps' windows: " + string.Join("; ", st.Unsupported),
					Foreground = _pal.Ink2,
					FontFamily = SegoeUi,
					FontSize = 12.0,
					TextWrapping = TextWrapping.Wrap,
					Margin = new Thickness(0.0, 6.0, 0.0, 0.0)
				});
			}
		}
		catch
		{
		}
	}
}
