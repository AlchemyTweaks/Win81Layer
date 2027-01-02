#nullable enable

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

// The taskbar's shape in the two looks. Premium: the window is see-through and the bar is drawn as two islands (Start and
// the apps, the tray and the clock) with rounded tiles inside them and small pills under the running apps. Classic: the
// flat full-width band. A bar on a side of the screen has no islands, only the rounded tiles. The islands are two plain
// borders that follow the layout, so there is nothing to compute or animate while the bar is at rest.
public partial class TaskbarWindow
{
	// Free space the apps keep from the screen edge and from the tray's island (DIP).
	internal static double BarSideInset => Look.Premium ? 8.0 : 0.0;

	private static double IslandGap => Look.Premium ? 22.0 : 8.0;

	private bool HasIslands => Look.Premium && _role != BarRole.Menu && (_role == BarRole.One || !OnSide);

	private void ApplyBarShape()
	{
		ResourceDictionary r = base.Resources;
		bool premium = Look.Premium;
		bool islands = HasIslands;
		double head = Headroom;
		bool one = _role == BarRole.One, side = one && OnSide;
		double bar = side ? HeightPx : TaskbarMetrics.BarHeight;
		// the same step twice: from the window's edge to the island, and from the island to a tile
		double step = bar >= 50.0 ? 4.0 : 3.0;
		double islandRadius = bar >= 50.0 ? 15.0 : bar >= 44.0 ? 13.0 : 11.0;
		double inset = step * 2.0;
		if (LikeDock)
		{
			islandRadius += 4.0;
		}
		if (MacTokens.Now.New)
		{
			islandRadius = MacTokens.Now.BarCorner(bar).Outer;
		}

		r["TB.TileMargin"] = !premium ? default : islands ? new Thickness(2.0, inset + head, 2.0, inset) : new Thickness(step, 2.0, step, 2.0);
		r["TB.TileRadius"] = premium ? new CornerRadius(islandRadius - step) : default;
		// in a dock the icon stands a little higher, over its dot
		r["TB.TileLift"] = !LikeDock || !islands ? default(Thickness) : !side ? new Thickness(0.0, head, 0.0, 4.0) : _position == "Left" ? new Thickness(4.0, 0.0, 0.0, 0.0) : new Thickness(0.0, 0.0, 4.0, 0.0);
		Thickness lift = (Thickness)r["TB.TileLift"];
		r["TB.FieldLift"] = new Thickness(0.0, head, 0.0, 0.0);   // (a field has no dot under it: the middle of the island)
		r["TB.TaskMargin"] = new Thickness(10.0, lift.Top, 10.0, lift.Bottom);
		r["TB.IndHeight"] = 3.0;
		r["TB.GlyphMargin"] = !premium ? default : islands ? new Thickness(1.0, inset + head, 1.0, inset) : new Thickness(step, 1.0, step, 1.0);
		r["TB.GlyphRadius"] = premium ? new CornerRadius(islandRadius - step - 1.0) : default;
		r["TB.ToolbarPadding"] = premium ? new Thickness(11.0, 0.0, 11.0, 0.0) : new Thickness(8.0, 0.0, 8.0, 0.0);
		r["TB.ToolbarPressed"] = premium ? Lift(3, DayBar) : Fz(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
		r["TB.ClockHover"] = premium ? Lift(1, DayBar) : Brushes.Transparent;
		r["TB.IndMargin"] = new Thickness(0.0, 0.0, 0.0, !premium ? 2.0 : islands ? inset + 1.0 : 3.0);
		r["TB.IndRadius"] = premium ? new CornerRadius(1.5) : default;
		r["TB.IndIdle"] = premium ? 6.0 : 22.0;
		r["TB.IndActive"] = premium ? 16.0 : 22.0;
		r["TB.IndMulti"] = premium ? 5.0 : 10.0;
		r["TB.IndMultiActive"] = premium ? 12.0 : 10.0;
		r["TB.UlAlign"] = premium ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
		r["TB.UlIdle"] = premium ? 6.0 : double.NaN;
		r["TB.UlActive"] = premium ? 16.0 : double.NaN;
		r["TB.UlMargin"] = premium ? r["TB.IndMargin"] : new Thickness(6.0, 0.0, 6.0, 2.0);
		r["TB.StartFrameThickness"] = premium ? default : new Thickness(1.0, 0.0, 1.0, 0.0);
		r["TB.StartInset"] = premium ? default : new Thickness(1.0, 0.0, 1.0, 0.0);
		r["TB.ShowDesktop"] = premium ? Brushes.Transparent : Fz(Color.FromArgb(0x11, 0xFF, 0xFF, 0xFF));
		r["TB.PopupEdge"] = premium ? Daylight.On ? Daylight.Rim : Look.Rim : Fz(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
		// upright, there is room for signs but not for words
		bool upright = OnSide && _role != BarRole.Menu;
		r["TB.Way"] = upright ? Orientation.Vertical : Orientation.Horizontal;
		r["TB.Words"] = upright ? Visibility.Collapsed : Visibility.Visible;
		r["TB.WordGap"] = upright ? default : new Thickness(5.0, 0.0, 0.0, 0.0);
		if (upright)
		{
			r["TB.ToolbarPadding"] = new Thickness(0.0, 8.0, 0.0, 9.0);
		}
		r["TB.IndH"] = HorizontalAlignment.Center;
		r["TB.IndV"] = VerticalAlignment.Bottom;
		r["TB.IndO"] = Orientation.Horizontal;
		r["TB.IndGap"] = new Thickness(3.0, 0.0, 0.0, 0.0);
		if (LikeDock && premium)
		{
			// a round dot under an open app, two when it has more windows
			r["TB.IndIdle"] = r["TB.IndActive"] = r["TB.IndMulti"] = r["TB.IndMultiActive"] = r["TB.UlIdle"] = r["TB.UlActive"] = 4.0;
			r["TB.IndHeight"] = 4.0;
			r["TB.IndRadius"] = new CornerRadius(2.0);
			r["TB.IndMargin"] = r["TB.UlMargin"] = new Thickness(0.0, 0.0, 0.0, islands ? step + 3.0 : 3.0);
			if (one)
			{
				ShapeOne(side, bar, step, inset, islandRadius - step, lift);
			}
		}
		else if (_role == BarRole.Menu)
		{
			r["TB.TileMargin"] = r["TB.GlyphMargin"] = new Thickness(1.0, 3.0, 1.0, 3.0);
			r["TB.TileRadius"] = r["TB.GlyphRadius"] = premium ? new CornerRadius(6.0) : default;
			r["TB.ToolbarPadding"] = new Thickness(8.0, 0.0, 8.0, 0.0);
			r["TB.StartFrameThickness"] = r["TB.StartInset"] = default(Thickness);
		}

		if (OverflowPopup.Child is RimBorder behind)
		{
			// what lights up behind the arrow follows the corner of its own panel
			behind.Resources["TB.GlyphMargin"] = new Thickness(1.0);
			behind.Resources["TB.GlyphRadius"] = premium ? new CornerRadius(Math.Max(3.0, behind.CornerRadius.TopLeft - behind.Padding.Left - behind.BorderThickness.Left - 1.0)) : ShellStyle.Now == StyleKind.Windows7 ? new CornerRadius(2.0) : default;
		}
		Visibility shown = islands ? Visibility.Visible : Visibility.Collapsed;
		AppIsland.Visibility = shown;
		TrayIsland.Visibility = LikeDock ? Visibility.Collapsed : shown;
		DockHit.Visibility = head > 0.0 || one ? Visibility.Visible : Visibility.Collapsed;
		DockHit.Margin = side ? new Thickness(0.0, -6.0, 0.0, -6.0) : new Thickness(-6.0, head, -6.0, 0.0);
		BarEdgeLine.Visibility = premium ? Visibility.Collapsed : Visibility.Visible;
		if (premium)
		{
			AppIsland.CornerRadius = TrayIsland.CornerRadius = new CornerRadius(islandRadius);
			// the network panel draws its body on its content; the panel itself needs one too, or its edge line stands alone
			NetworkFlyoutRoot.SetResourceReference(Border.BackgroundProperty, "TB.NetworkBackground");
			AppIsland.Margin = side ? new Thickness(step, -6.0, step, -6.0) : LikeDock ? new Thickness(-6.0, step + head, -6.0, step) : new Thickness(2.0 - step, step, 2.0 - step, step);
			// the strip to the right of the island stays the show-desktop corner; its width is the flyouts' distance from the edge
			TrayIsland.Margin = new Thickness(-6.0, step, 6.0, step);
			ShowDesktop.Width = 6.0;
			ActionCenterBtn.Margin = islands && !one ? new Thickness(0.0, 0.0, step, 0.0) : default;
			OverflowChevron.FontSize = _role == BarRole.Menu ? 10.0 : 12.0;
			if (_role == BarRole.Menu)
			{
				// one plain strip from edge to edge
				AppIsland.Visibility = Visibility.Visible;
				Grid.SetColumn(AppIsland, 0);
				Grid.SetColumnSpan(AppIsland, 7);
				AppIsland.Margin = default;
				AppIsland.CornerRadius = default;
				AppIsland.BorderThickness = default;
				ActionCenterBtn.Margin = default;
			}
		}
	}

	// Everything on one island: Start, the search and the tray stand on the same line as the apps, which is a little off the
	// middle to leave room for the dots, while what lights up under the mouse fills the island evenly. At a side of the screen
	// the places are squares, and the dots lie towards the edge.
	private void ShapeOne(bool side, double bar, double step, double inset, double round, Thickness lift)
	{
		ResourceDictionary r = base.Resources;
		Thickness tray;
		if (side)
		{
			bool left = _position == "Left";
			double pad = (Place - 4.0 - BarIcon) * 0.5, dot = step + 3.0 - (bar - Place) * 0.5;
			r["TB.BarHeight"] = Place;
			r["TB.TileMargin"] = new Thickness((Place - bar) * 0.5 + inset);
			r["TB.TaskMargin"] = new Thickness(lift.Left + pad, 0.0, lift.Right + pad, 0.0);
			r["TB.IndMargin"] = r["TB.UlMargin"] = left ? new Thickness(dot, 0.0, 0.0, 0.0) : new Thickness(0.0, 0.0, dot, 0.0);
			r["TB.IndH"] = r["TB.UlAlign"] = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
			r["TB.IndV"] = VerticalAlignment.Center;
			r["TB.IndO"] = Orientation.Vertical;
			r["TB.IndGap"] = new Thickness(0.0, 3.0, 0.0, 0.0);
			tray = new Thickness(inset - lift.Left, 1.0, inset - lift.Right, 1.0);
		}
		else
		{
			r["TB.BarHeight"] = HeightPx;
			tray = new Thickness(1.0, inset, 1.0, inset - lift.Bottom);
		}
		r["TB.GlyphMargin"] = r["TB.TileMargin"];
		r["TB.GlyphRadius"] = new CornerRadius(round);
		r["TB.StartInset"] = lift;
		TaskHost.Width = side ? Place : double.NaN;
		TrayRoot.Margin = lift;
		TrayRoot.Resources["TB.GlyphMargin"] = tray;
		TrayRoot.Resources["TB.GlyphRadius"] = new CornerRadius(round - 1.0);
		double line = bar - 2.0 * inset - 8.0;
		foreach (Border split in new[] { _split, _splitTray })
		{
			(split.Width, split.Height) = side ? (line, 1.0) : (1.0, line);
			split.Margin = side ? new Thickness(0.0, 6.0, 0.0, 6.0) : new Thickness(6.0, 0.0, 6.0, 0.0);
			split.VerticalAlignment = VerticalAlignment.Center;
			split.HorizontalAlignment = HorizontalAlignment.Center;
		}
		if (!side)
		{
			_split.Margin = new Thickness(6.0, lift.Top, 6.0, lift.Bottom);
		}
		else
		{
			_split.Margin = new Thickness(lift.Left, 6.0, lift.Right, 6.0);
		}
	}

	// The islands' fill, and the window behind them: see-through, but not to the mouse.
	private void ApplyBarSurface()
	{
		if (!Look.Premium)
		{
			return;
		}
		// (_barBody, not the window's own background: that one is see-through once this has run, and "Transparent" is white)
		string kind = BodyKind;
		Color body = SurfaceBody;
		byte alpha = DarkRest.Visuals ? (byte)0xF4 : (byte)System.Math.Max(_barBody.A, (byte)0xD8);
		GlassBack.BarGlass? glass = kind != GlassBack.SolidId ? BarGlass(body, kind) : null;
		bool day = DayBar;
		if (kind == GlassBack.ClearId && glass != null)
		{
			alpha = glass.Alpha;
		}
		Brush fill = Look.Body(body, alpha);
		base.Resources["TB.Island"] = kind == "None" ? Brushes.Transparent : fill;
		AppIsland.BorderBrush = TrayIsland.BorderBrush = kind == "None" ? Brushes.Transparent : day ? Daylight.Rim : Look.Rim;
		Size whole = _role == BarRole.One && OnSide ? new Size(HeightPx, System.Math.Max(1.0, base.ActualHeight)) : new Size(System.Math.Max(1.0, base.ActualWidth), HeightPx);
		foreach (RimBorder island in new[] { AppIsland, TrayIsland })
		{
			island.Panel = true;
			if (glass?.Pane != null)
			{
				island.SetPane(_under != null && _underBody == body ? _under : glass.Pane, part: true);
			}
			else
			{
				island.SetGlass(glass?.Image, whole);
			}
		}
		// without a body the symbols and the clock need an edge of their own on the picture
		TrayRoot.Effect = kind != GlassBack.NoneId ? null : day ? OnBrightPicture : OnPicture;
		if (_role is BarRole.Menu or BarRole.One)
		{
			LeftCluster.Effect = TrayRoot.Effect;
		}
		// beside a dock, and between islands that lie on a window, the mouse reaches what is under them
		base.Background = Headroom > 0.0 || _role == BarRole.One || (_noStrip && HasIslands) ? Brushes.Transparent : HasIslands || _role == BarRole.Menu ? Look.HitOnly : fill;
		base.Resources["TB.Lift1"] = base.Resources["TB.ClockHover"] = Lift(1, day);
		base.Resources["TB.Lift2"] = Lift(2, day);
		base.Resources["TB.Lift3"] = base.Resources["TB.ToolbarPressed"] = Lift(3, day);
		base.Resources["TB.BtnHover"] = Lift(1, day);
		base.Resources["TB.BtnActive"] = Lift(2, day);
		base.Resources["TB.BtnPressed"] = Lift(3, day);
		base.Resources["TB.BtnRunning"] = Brushes.Transparent;
		base.Resources["TB.GlyphHover"] = Lift(1, day);
		base.Resources["TB.GlyphPressed"] = Lift(3, day);
		if (Magnifies && !Motion.Still)   // (with reduced motion no icon grows: then it has a wash as elsewhere)
		{
			// the icon itself answers the mouse, and in a dock the dot tells which app is in front
			base.Resources["TB.BtnHover"] = Brushes.Transparent;
			if (LikeDock)
			{
				base.Resources["TB.BtnActive"] = Brushes.Transparent;
				base.Resources["TB.BtnPressed"] = Brushes.Transparent;
				base.Resources["TB.GlyphHover"] = base.Resources["TB.GlyphPressed"] = Brushes.Transparent;
			}
		}
		if (_role == BarRole.One)
		{
			TrayRoot.Resources["TB.GlyphHover"] = Lift(1, day);
			TrayRoot.Resources["TB.GlyphPressed"] = Lift(3, day);
			_split.Background = _splitTray.Background = Lift(3, day);
		}
	}

	// The wallpaper's glass for this bar; null until it is made (the solid body shows meanwhile).
	private GlassBack.BarGlass? BarGlass(Color body, string kind)
	{
		System.Drawing.Rectangle monitor = SettingsStore.ReadOnlyDiagnostics ? new System.Drawing.Rectangle(0, 0, 1920, 1080) : (_screen ?? System.Windows.Forms.Screen.PrimaryScreen!).Bounds;
		int thick = (int)System.Math.Round(HeightPx * (SettingsStore.ReadOnlyDiagnostics ? 1.0 : DpiScale()));
		System.Drawing.Rectangle strip = _position switch
		{
			"Left" => new System.Drawing.Rectangle(monitor.X, monitor.Y, thick, monitor.Height),
			"Right" => new System.Drawing.Rectangle(monitor.Right - thick, monitor.Y, thick, monitor.Height),
			_ => new System.Drawing.Rectangle(monitor.X, _position == "Top" ? monitor.Y : monitor.Bottom - thick, monitor.Width, thick)
		};
		return GlassBack.ForBar(monitor, strip, body, kind, () => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, (System.Action)OnBarGlass));
	}

	private Color SurfaceBody => DarkRest.Visuals ? DarkRestPalette.PopupColor : Daylight.On ? Daylight.Body(_barBody) : _barBody;

	// Whether the signs of a bar without a body lie on a light picture; what it was before, until the picture has been read.
	private void SeeBehind() => _onBright = BodyKind == GlassBack.NoneId && (BarGlass(SurfaceBody, GlassBack.NoneId)?.Bright ?? _onBright);

	private void OnBarGlass()
	{
		if (_stopped)
		{
			return;   // (a bar that is gone must not ask for the glass of the one that stands there now)
		}
		bool was = _onBright;
		SeeBehind();
		if (was != _onBright)
		{
			ApplyTaskbarColor();   // (the signs turn dark or white with the picture)
			return;
		}
		ApplyBarSurface();
	}

	// The flyouts' own bands and bodies step back when the panel behind them is glass.
	private void ApplyGlassBands()
	{
		bool glass = GlassBack.On;
		base.Resources["TB.NetworkInner"] = glass ? Brushes.Transparent : base.Resources["TB.NetworkBackground"];
		if (DarkRest.Visuals ? glass : Look.Premium && !Daylight.On)   // (the coloured tiles belong to Windows 8.1)
		{
			base.Resources["TB.NetworkWifiTile"] = base.Resources["TB.NetworkConnectionsTile"] = base.Resources["TB.NetworkTroubleshootTile"] = Look.Lift1;
			base.Resources["TB.NetworkBorder"] = base.Resources["TB.SoundBorder"];
		}
		if (glass)
		{
			base.Resources["TB.NetworkHeader"] = Lift(1, Daylight.On);
			base.Resources["TB.NetworkFooter"] = base.Resources["TB.SoundFooter"] = base.Resources["TB.ClockFooter"] = Daylight.On ? Daylight.Dim : Look.Dim;
		}
	}

	private static readonly System.Windows.Media.Effects.DropShadowEffect OnPicture = Shade(Colors.Black, 0.9), OnBrightPicture = Shade(Colors.White, 0.7);

	private static System.Windows.Media.Effects.DropShadowEffect Shade(Color c, double strength)
	{
		System.Windows.Media.Effects.DropShadowEffect e = new System.Windows.Media.Effects.DropShadowEffect
		{
			Color = c, BlurRadius = 5.0, ShadowDepth = 0.0, Opacity = strength, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
		};
		e.Freeze();
		return e;
	}

	internal static string BarBody(string? setting) => setting is GlassBack.ClearId or GlassBack.SolidId or "None" ? setting : GlassBack.GlassId;

	// The apps' tray icons wait behind the arrow; the ones dragged out of it (AppSettings.TrayForceShown) stay on the bar.
	internal static bool TrayQuiet(AppSettings s) => s.TrayAppIcons == "Hidden" || (s.TrayAppIcons != "All" && Look.Premium);

	// The clock: with the date under it or the time alone. In Premium its box is no wider than its text needs, so the gap
	// before it is the tray's own.
	private void ApplyClockText()
	{
		bool date = SettingsStore.Current.ClockShowDate;
		ClockDate.Visibility = date ? Visibility.Visible : Visibility.Collapsed;
		if (_role == BarRole.One)
		{
			ClockInLine(_orientedVertical != true);
		}
		if (_orientedVertical == true)
		{
			return;
		}
		if (_role == BarRole.Menu)
		{
			ClockText.MinWidth = 0.0;
			ClockText.Margin = new Thickness(9.0, 0.0, 13.0, 0.0);
			return;
		}
		if (_role == BarRole.One)
		{
			ClockText.MinWidth = 0.0;
			ClockText.Margin = new Thickness(9.0, 0.0, 13.0, 2.0);   // (on the line of the icons, which stand over their dots)
			return;
		}
		ClockText.MinWidth = !Look.Premium ? (date ? 70.0 : 40.0) : date ? 60.0 : 36.0;
		ClockText.Margin = Look.Premium ? new Thickness(9.0, 0.0, 11.0, 0.0) : new Thickness(12.0, 0.0, 12.0, 0.0);
	}

	// A tray setting changed: sort the icons again (off the UI thread's current turn, like any other scan).
	internal static void RaiseTrayChanged()
	{
		TraySymbols.Reload();
		RaiseTaskbarSizeChanged();
		RaiseTaskbarButtonsChanged();
		TrayLayoutChanged?.Invoke();
	}

	private static event System.Action? TrayLayoutChanged;
}

// QA (--looktest): this bar with sample apps, laid out at a width and drawn on a transparent bitmap.
public partial class TaskbarWindow
{
	internal System.Windows.Media.Imaging.BitmapSource QaLookStrip(double width, string[] exes, out Rect start, out Rect tray)
	{
		_isPrimary = _role != BarRole.Dock;
		_pinItems.Clear();
		int i = 0;
		foreach (string exe in exes)
		{
			// one running, one in front, one with two windows, the rest only pinned
			PinnedTile tile = new PinnedTile { Name = System.IO.Path.GetFileNameWithoutExtension(exe), LaunchPath = exe, ExePath = exe, Icon = AppInventory.LoadIcon(exe, 48) };
			tile.IsRunning = i is 0 or 2 or 3 or 5;
			tile.IsForeground = i == 2;
			tile.MultiInstance = i == 3;
			_pinItems.Add(tile);
			i++;
		}
		_toolbars.Clear();
		_toolbars.Add(new ToolbarVm { Name = "Desktop", Path = "C:\\" });
		ApplyTaskbarSize();
		ApplyTaskbarColor();
		ApplyStartGlyph();
		_tray.VolumePct = 60;
		_tray.Muted = false;
		_tray.SetNetwork(up: true, wifi: false);
		TrayPanel.Visibility = Visibility.Visible;
		System.DateTime sample = new System.DateTime(2026, 12, 25, 18, 30, 0);
		TellTime(sample);
		FrameworkElement root = (FrameworkElement)base.Content;
		for (int pass = 0; pass < 4; pass++)
		{
			root.Measure(new Size(width, HeightPx));
			root.Arrange(new Rect(0.0, 0.0, width, HeightPx));
			root.UpdateLayout();
			ReflowAppStrip();
		}
		root.UpdateLayout();
		start = StartButton.TransformToAncestor(root).TransformBounds(new Rect(StartButton.RenderSize));
		tray = TrayRoot.TransformToAncestor(root).TransformBounds(new Rect(TrayRoot.RenderSize));
		System.Windows.Media.Imaging.RenderTargetBitmap rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)width, (int)HeightPx, 96.0, 96.0, PixelFormats.Pbgra32);
		rtb.Render(root);
		return rtb;
	}

	// Pinned like this, does the open window stand under the pin? Else it has a button of its own.
	internal (bool Under, int Buttons, ImageSource? Icon) QaUnderPin(PinnedApp pin, nint window)
	{
		_pinItems.Clear();
		_allTiles.Clear();
		_groups.Clear();
		_pinsByExe.Clear();
		_pinsByExeName.Clear();
		_pinsByAumid.Clear();
		PinnedTile tile = new PinnedTile { Name = pin.Name, LaunchPath = pin.LaunchPath, Args = pin.Args, ExePath = pin.ExePath, AumidExplicit = pin.Aumid, Icon = CachedPinIcon(pin) };
		_allTiles.Add(tile);
		_pinItems.Add(tile);
		IndexPin(pin, tile);
		ApplyLive(GatherLive(0, (uint)System.Environment.ProcessId, "", false, 0, true).FindAll(w => w.Hwnd == window), 0, false);
		return (tile.IsRunning && tile.RunningHwnds.Contains(window), _tasks.Count, tile.Icon);
	}

	private System.Collections.Generic.IEnumerable<RimBorder> QaGlassPanels() => new[] { NetworkFlyoutRoot, VolumeFlyoutRoot, ClockFlyoutRoot };

	internal System.Collections.Generic.IEnumerable<string> QaWithoutGlass() => System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(QaGlassPanels(), p => !p.HasGlass), p => p.Name);

	internal void QaDropGlass()
	{
		foreach (RimBorder p in QaGlassPanels())
		{
			p.SetGlass(null, default);
		}
	}

	// The bar again after its settings changed, and what those settings are about.
	internal System.Windows.Media.Imaging.BitmapSource QaRedraw(double width, out string state)
	{
		ApplyBarButtons();
		ApplyTaskbarSize();
		ApplyTaskbarColor();
		FrameworkElement root = (FrameworkElement)base.Content;
		for (int pass = 0; pass < 3; pass++)
		{
			root.Measure(new Size(width, HeightPx));
			root.Arrange(new Rect(0.0, 0.0, width, HeightPx));
			root.UpdateLayout();
			ReflowAppStrip();
		}
		root.UpdateLayout();
		string fill = TrayIsland.HasGlass ? "glass" : TrayIsland.Background is SolidColorBrush b ? b.Color.A.ToString("X2") : TrayIsland.Background is LinearGradientBrush g ? g.GradientStops[0].Color.A.ToString("X2") : "none";
		state = $"fill={fill} rim={(TrayIsland.BorderBrush == Brushes.Transparent ? "no" : "yes")} shade={(TrayRoot.Effect != null ? "yes" : "no")} date={(ClockDate.IsVisible || ClockDate.Visibility == Visibility.Visible ? "yes" : "no")} tray={TrayIsland.ActualWidth:0}";
		System.Windows.Media.Imaging.RenderTargetBitmap rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)width, (int)HeightPx, 96.0, 96.0, PixelFormats.Pbgra32);
		rtb.Render(root);
		return rtb;
	}

	// The mouse over every button of the bar at once: each highlight has round corners and stays inside its island.
	internal (bool Ok, string Note) QaHighlights(string png)
	{
		FrameworkElement root = (FrameworkElement)base.Content;
		(Rect app, Rect tray, _) = QaIslands();
		System.Collections.Generic.List<FrameworkElement> targets = new System.Collections.Generic.List<FrameworkElement>();
		void Walk(DependencyObject at, System.Action<FrameworkElement> found)
		{
			for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
			{
				DependencyObject child = VisualTreeHelper.GetChild(at, i);
				// (not IsVisible: the bar hides itself while the user has a fullscreen app in front)
				if (child is FrameworkElement { Visibility: Visibility.Visible } e)
				{
					found(e);
					Walk(e, found);
				}
			}
		}
		Walk(root, e =>
		{
			if (e is Button || ReferenceEquals(e, ClockPanel))
			{
				targets.Add(e);
			}
		});
		System.Collections.Generic.List<string> bad = new System.Collections.Generic.List<string>();
		int seen = 0;
		foreach (FrameworkElement t in targets)
		{
			string name = t.Name.Length > 0 ? t.Name : (t.DataContext as ToolbarVm)?.Name ?? (t.DataContext as PinItem)?.GetType().Name ?? t.GetType().Name;
			PretendMouseOver(t);
			root.UpdateLayout();
			int lit = 0;
			Walk(t, e =>
			{
				if (e is not Border b || (b.Background as SolidColorBrush)?.Color.A is null or 0 || b.ActualHeight < 12.0)
				{
					return;
				}
				lit++;
				Rect r = b.TransformToAncestor(root).TransformBounds(new Rect(b.RenderSize));
				bool inside = Rect.Inflate(app, -2.0, -2.0).Contains(r) || Rect.Inflate(tray, -2.0, -2.0).Contains(r);
				if (!inside || b.CornerRadius.TopLeft < 4.0)
				{
					bad.Add($"{name} {r} radius={b.CornerRadius.TopLeft}");
				}
			});
			seen += lit;
			if (lit == 0)
			{
				bad.Add(name + " does not light up");
			}
		}
		System.Windows.Media.Imaging.RenderTargetBitmap rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)HeightPx, 96.0, 96.0, PixelFormats.Pbgra32);
		rtb.Render(root);
		System.Windows.Media.Imaging.PngBitmapEncoder enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
		enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
		using (System.IO.FileStream fs = System.IO.File.Create(png))
		{
			enc.Save(fs);
		}
		return (bad.Count == 0 && targets.Count >= 12, bad.Count == 0 ? $"{targets.Count} buttons, {seen} highlights" : string.Join(" ; ", bad));
	}

	// Sets IsMouseOver itself (it is read-only), so the templates' own hover triggers run without a real mouse.
	internal static void PretendMouseOver(DependencyObject target)
	{
		const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
		object? key = typeof(UIElement).GetField("IsMouseOverPropertyKey", any)?.GetValue(null);
		if (key is DependencyPropertyKey k)
		{
			target.SetValue(k, true);
		}
	}

	// QA: where the window really is (it must stay off the screens in a test).
	internal string QaWhere()
	{
		bool ok = GetWindowRect(new System.Windows.Interop.WindowInteropHelper(this).Handle, out RECT r);
		return $"known={ok} {r.left},{r.top} to {r.right},{r.bottom}";
	}

	internal bool QaOffScreen()
	{
		nint h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
		return GetWindowRect(h, out RECT r) && r.right <= -1000 && r.bottom <= -1000;
	}

	internal FrameworkElement QaTrayRoot => TrayRoot;

	internal (Rect App, Rect Tray, bool Shown) QaIslands()
	{
		FrameworkElement root = (FrameworkElement)base.Content;
		return (AppIsland.TransformToAncestor(root).TransformBounds(new Rect(AppIsland.RenderSize)), TrayIsland.TransformToAncestor(root).TransformBounds(new Rect(TrayIsland.RenderSize)), AppIsland.IsVisible);
	}
}
