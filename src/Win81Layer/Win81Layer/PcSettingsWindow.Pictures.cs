#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// The pictures beside the rows: how the screen looks with what is chosen there, and in an open list how it would look with
// each of the others. Rows that change nothing one can see have a sign in the same place, so that all words begin in one line.
public partial class PcSettingsWindow
{
	private const double PictureWidth = 62.0, PictureHeight = 38.0, PictureRow = 54.0;

	private static readonly HashSet<string> PicturePages = new HashSet<string>(StringComparer.Ordinal) { "taskbar", "appearance", "appearance/frames", "files", "start", "programs" };

	private sealed class Shot
	{
		internal SceneView View = null!;

		internal Func<Scene, int, Scene> Make = null!;

		internal Func<int> Chosen = null!;
	}

	private readonly List<Shot> _shots = new List<Shot>();

	private int _shotsGen = -1;

	private bool _shotsLater;

	internal IReadOnlyList<(string Id, SceneView View)> QaShots => _shots.Select(s => ((string)s.View.Tag, s.View)).ToList();

	private static Scene Bare(Scene s) => s with { HasWindow = false, Widgets = false, BarGone = false, MenuGone = false };

	// (a window close enough to see its corner)
	private static Scene Corner(Scene s)
	{
		Scene n = s with { Max = false, HasWindow = true, BarGone = true, MenuGone = true };
		return n with { Look = n.ButtonsLeft ? new Rect(36.0, 14.0, 84.0, 84.0 * Scene.H / Scene.W) : new Rect(96.0, 14.0, 84.0, 84.0 * Scene.H / Scene.W) };
	}

	private static Scene Folder(Scene s) => s with { Files = FilesLook.Wanted(SettingsStore.FastSnapshot), Tabs = FilesLook.Wanted(SettingsStore.FastSnapshot) == StyleKind.Windows11 || FilesKept.Get("tabs") != "0", AsText = FileWay.Plainly, SidePictures = SettingsStore.FastSnapshot.FilesSideSigns == "Pictures", Close = FilesKept.Get("close") == "1", FilesFirst = FilesKept.Get("mixed") != "1" };

	private static Scene Folder(Scene s, Rect look) => Folder(s) with { Look = look };

	private static Rect Part(double x, double y, double w) => new Rect(x, y, w, w * Scene.H / Scene.W);

	// What each row's choice does to the screen: the scene as it is now, and which choice.
	private static readonly Dictionary<string, Func<Scene, int, Scene>> Shows = new Dictionary<string, Func<Scene, int, Scene>>(StringComparer.Ordinal)
	{
		["taskbar.position"] = (s, i) => Bare(s) with { Edge = new[] { "Bottom", "Top", "Left", "Right" }[i] },
		["taskbar.size"] = (s, i) => Near(Bare(s) with { Size = i }, 1.4),
		["taskbar.menubar"] = (s, i) => s with { Menu = i == 1 && !s.Joined, Joined = i == 1 && s.Joined, Center = i == 1 || s.Center },
		["taskbar.joined"] = (s, i) => Bare(s) with { Joined = i == 1, Menu = i == 0 },
		["taskbar.makeroom"] = (s, i) => s with { Max = true, BarGone = i == 1, MenuGone = i == 1 && SettingsStore.FastSnapshot?.MenuBarStays != true },
		["taskbar.menubarstays"] = (s, i) => s with { Max = true, BarGone = true, MenuGone = i == 0 },
		["taskbar.magnify"] = (s, i) => Near(Bare(s) with { Grown = i == 1 ? 2 : -1 }, 1.4),
		["taskbar.hop"] = (s, i) => Near(Bare(s) with { Hop = i == 1 ? 3 : -1 }, 1.4),
		["taskbar.minimize"] = (s, i) => s with { Leaves = new[] { "genie", "scale", "windows" }[i] },
		["taskbar.alignment"] = (s, i) => Bare(s) with { Center = i == 1 },
		["taskbar.combine"] = (s, i) => Bare(s) with { Labels = i > 0, Crowded = i == 2, Search = "", Views = false },
		["taskbar.color"] = (s, i) => Bare(s) with { Paint = new[] { "Wallpaper", "Start", "Transparent" }[i] },
		["taskbar.body"] = (s, i) => Near(Bare(s) with { Body = new[] { GlassBack.GlassId, GlassBack.ClearId, GlassBack.SolidId, "None" }[i] }, 1.4),
		["taskbar.autohide"] = (s, i) => s with { Max = true, BarGone = i == 1, Under = false },
		["taskbar.floats"] = (s, i) => s with { Max = true, Under = i == 1, BarGone = false },
		["taskbar.perfmon"] = (s, i) => Clock(s with { Meter = i == 1 }),
		["taskbar.alldisplays"] = (s, i) => Bare(s) with { Displays = true, SameBars = i == 1 },
		["taskbar.searchbtn"] = (s, i) => s.Menu ? Bare(s) with { Search = new[] { "", "Menu", "Sign", "Field" }[i], Look = i == 1 ? Clock(s).Look : s.NearBar(1.5) } : Near(Bare(s) with { Search = new[] { "", "Sign", "Field", "Field" }[i] }, 1.5),
		["taskbar.taskviewbtn"] = (s, i) => Near(Bare(s) with { Views = i == 1 }, 1.7),
		["taskbar.acbtn"] = (s, i) => Clock(s with { Quick = i == 1 }),
		["taskbar.acpos"] = (s, i) => Clock(s with { Quick = true, QuickFirst = i == 1 }),
		["taskbar.symbols"] = (s, i) => Clock(s with { Quick = false, FullSigns = i == 0, OldSigns = i == 2 }, 3.8),
		["taskbar.clockdate"] = (s, i) => Clock(s with { Date = i == 1 }, 4.0),
		["taskbar.snap"] = (s, i) => i == 1 ? s with { HasWindow = false, Panel = "snap" } : s,
		["taskbar.widgets"] = (s, i) => Bare(s) with { Widgets = i == 1 },
		["taskbar.hotcorners"] = (s, i) => s with { Panel = i == 1 ? "corners" : "" },
		["taskbar.edgecharms"] = (s, i) => i == 1 ? s with { Panel = "charms", Arrow = "right" } : s,
		["taskbar.switcheredge"] = (s, i) => s with { Panel = i == 1 ? "switcher" : "" },
		["taskbar.switchermode"] = (s, i) => s with { Panel = "switcher", Arrow = i == 1 ? "edge" : "corner" },
		["appearance.style"] = (s, _) => s,
		["appearance.shelllook"] = (s, i) => s with { Square = i == 1, Style = i == 1 && s.Style is StyleKind.Mac or StyleKind.Windows11 ? StyleKind.Windows81 : s.Style is StyleKind.Windows81 or StyleKind.Windows7 && i == 0 ? StyleKind.Windows11 : s.Style, Menu = s.Menu && i == 0 },
		["appearance.design"] = (s, i) => Bare(s) with { Center = true, Panel = i == 0 ? "list" : "listbefore", PanelBody = GlassBack.GlassId, Look = Part(46.0, 56.2, 124.0) },
		["appearance.glass"] = (s, i) => s with { HasWindow = false, Panel = "start", PanelBody = new[] { GlassBack.GlassId, GlassBack.ClearId, GlassBack.SolidId }[i], Look = s.Menu ? Part(0.0, 0.0, 120.0) : s.Look },
		["appearance.windowglass"] = (s, i) => s with { Glass = i < 2, Behind = i == 0 ? GlassBack.GlassId : GlassBack.SolidId, BarGone = true, MenuGone = true, Look = Part(30.0, 12.0, 158.0) },
		["appearance.frameaccent"] = (s, _) => Corner(s with { Style = StyleKind.Windows81 }),
		["appearance.frames"] = (s, _) => Corner(s),
		["frames.others"] = (s, i) => Corner(s with { WinButtons = true, ButtonsLeft = false, OnlyTitle = true, PaleTitle = i == 0, Glass = i == 1 && s.Glass, Style = i == 1 ? s.Style : StyleKind.Windows11 }),
		["frames.buttons"] = (s, i) => Corner(s with { ButtonsLeft = i == 1 }),
		["frames.buttonsize"] = (s, i) => Corner(s with { ButtonSize = i }),
		["frames.transparency"] = (s, i) => s with { Glass = i == 1, BarGone = true, MenuGone = true, Look = Part(36.0, 14.0, 144.0) },
		["frames.shadows"] = (s, i) => Corner(s with { Shadow = i == 1 }),
		["frames.blur"] = (s, i) => Corner(s with { Style = StyleKind.Windows7, Tint = i / 100.0 * 0.7 }),
		["frames.caption"] = (s, i) => Corner(s with { Style = StyleKind.Windows81, PaleTitle = i == 1 }),
		["files.on"] = (s, i) => i == 1 ? Folder(s) : s with { Files = StyleKind.Windows11, Glass = false, Tabs = true },
		["files.style"] = (s, i) => Folder(s) with { Files = i switch { 1 => StyleKind.Mac, 2 => StyleKind.Windows11, 3 => StyleKind.Windows81, 4 => StyleKind.Windows7, _ => ShellStyle.Now }, Tabs = i == 2 || i == 0 && ShellStyle.Now == StyleKind.Windows11 },
		["files.tabs"] = (s, i) => Folder(s, Part(40.0, 0.0, 120.0)) with { Tabs = i == 0 },
		["files.elsewhere"] = (s, i) => Folder(s) with { Two = i == 1, Tabs = i == 0 },
		["files.way"] = (s, i) => Folder(s, FilesLook.Wanted(SettingsStore.FastSnapshot) == StyleKind.Mac ? Part(64.0, 4.0, 96.0) : Part(24.0, 8.0, 96.0)) with { AsText = i == 1 },
		["files.signs"] = (s, i) => Folder(s, Part(8.0, 8.0, 86.0)) with { SidePictures = i == 1 },
		["files.view"] = (s, i) => Folder(s) with { View = i switch { 2 => FileView.Icons, 3 => FileView.Tiles, 4 => FileView.Columns, _ => FileView.Details } },
		["files.close"] = (s, i) => Folder(s, Part(60.0, 24.0, 140.0)) with { Close = i == 1 },
		["files.first"] = (s, i) => Folder(s, Part(62.0, 26.0, 90.0)) with { FilesFirst = i == 1 },
		["files.ends"] = (s, i) => Folder(s, Part(62.0, 26.0, 90.0)) with { Ends = i == 1 },
		["files.hidden"] = (s, i) => Folder(s, Part(62.0, 26.0, 90.0)) with { Hidden = i == 1 },
		["start.style"] = (s, i) => s with { HasWindow = false, Panel = i == 0 ? "start" : "tiles" },
		["start.boot"] = (s, i) => s with { HasWindow = false, Panel = i == 0 ? "" : SettingsStore.FastSnapshot?.Win7StartMenuEnabled == true ? "start" : "tiles" },
		["start.tiles"] = (s, i) => s with { Panel = "tiles", SmallTiles = i == 1 },
		["start.packed"] = (s, i) => s with { Panel = "tiles", Packed = i == 1 },
		["start.searchstyle"] = (s, i) => s with { HasWindow = false, Panel = i == 0 ? "search" : "pane" }
	};

	internal static IEnumerable<string> QaPictureIds => Shows.Keys;

	// (how many choices a row has: what its list offers, else two)
	internal static int QaChoices(string id) => id switch
	{
		"taskbar.position" or "taskbar.body" => 4,
		"taskbar.size" or "taskbar.symbols" or "taskbar.minimize" or "taskbar.color" or "taskbar.searchbtn" or "appearance.glass" or "frames.buttonsize" => 3,
		"files.style" => 5,
		"files.view" => 5,
		"appearance.style" or "appearance.frameaccent" or "appearance.frames" => 1,
		_ => 2
	};

	internal static Scene QaScene(string id, Scene now, int i) => Shows[id](now, i);

	private static Scene Near(Scene s, double zoom = 2.0) => s with { Look = s.NearBar(zoom) };

	private static Scene Clock(Scene s, double zoom = 2.6) => Bare(s) with { Look = s.NearClock(zoom) };

	private static readonly Dictionary<string, int> RowSigns = new Dictionary<string, int>(StringComparer.Ordinal)
	{
		["taskbar.publicaddress"] = 0xE909, ["taskbar.logofolder"] = 0xE838, ["taskbar.lock"] = 0xE72E, ["taskbar.icons"] = 0xE71D, ["taskbar.widgetadd"] = 0xE710, ["taskbar.screenshot"] = 0xE722, ["taskbar.acextra"] = 0xE707,
		["appearance.colors"] = 0xE790, ["appearance.rest"] = 0xE708, ["appearance.background"] = 0xE91B, ["appearance.pictures"] = 0xE8B9, ["appearance.accountpicture"] = 0xE77B, ["appearance.pointers"] = 0xE8B0, ["appearance.icons"] = 0xE8B7,
		["appearance.iconshape"] = 0xE71A, ["appearance.deskfolders"] = 0xE8B7, ["appearance.iconfolder"] = 0xE838, ["appearance.shellicons"] = 0xE74D, ["appearance.appicons"] = 0xE71D, ["appearance.sounds"] = 0xE767,
		["appearance.soundfolder"] = 0xE838, ["appearance.motion"] = 0xE916, ["appearance.wincolors"] = 0xE790, ["appearance.themes"] = 0xE771, ["appearance.picturefit"] = 0xE9A6, ["appearance.wallpaper81"] = 0xE91B,
		["frames.optimize"] = 0xE945, ["launcher.diagnostics"] = 0xE9D9, ["programs.show"] = 0xE786,
		["files.only"] = 0xE8B7, ["files.pick"] = 0xE8E5, ["files.pickleave"] = 0xE71D, ["files.begin"] = 0xE80F, ["files.open"] = 0xE8A7, ["files.same"] = 0xE8A9, ["files.forget"] = 0xE777, ["files.native"] = 0xEC50, ["files.options"] = 0xE713,
		["start.weathercity"] = 0xE81D, ["start.weatherunits"] = 0xE706, ["start.news"] = 0xE8A1, ["start.newsfeed"] = 0xE71B, ["start.newsapp"] = 0xE8A7, ["start.google"] = 0xE715, ["start.searchfiles"] = 0xE8A5,
		["start.searchengine"] = 0xE774, ["start.explore"] = 0xE707, ["start.windows"] = 0xE713, ["taskbar.windows"] = 0xE713
	};

	private static readonly Dictionary<string, string> RowPrograms = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		["programs.notes"] = "notes", ["programs.photos"] = "photos", ["programs.play"] = "play", ["programs.calc"] = "calc", ["programs.run"] = "run", ["programs.about"] = "about", ["programs.reg"] = "reg", ["programs.pol"] = "pol", ["programs.svc"] = "svc", ["programs.tsk"] = "tsk", ["programs.seek"] = "seek"
	};

	// Called for every row a page adds.
	private void Illustrate(string page, FrameworkElement row)
	{
		if (!PicturePages.Contains(page))
		{
			return;
		}
		FrameworkElement at = row is StackPanel { Children.Count: > 0 } host && host.Children[0] is Grid top ? top : row;
		string id = System.Windows.Automation.AutomationProperties.GetAutomationId(at);
		if (id.Length == 0)
		{
			id = System.Windows.Automation.AutomationProperties.GetAutomationId(row);
		}
		Grid? shell = at as Grid ?? (at as ContentControl)?.Content as Grid;
		if (id.Length == 0 || shell == null || shell.ColumnDefinitions.Count != 2 || double.IsNaN(shell.Height))
		{
			return;
		}
		FrameworkElement left;
		if (Shows.TryGetValue(id, out Func<Scene, int, Scene>? make))
		{
			left = Picture(id, shell, make);
		}
		else if (RowPrograms.TryGetValue(id, out string? program))
		{
			Image icon = new Image { Source = AppArt.Of(program, 32), Width = 32.0, Height = 32.0 };
			RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
			left = icon;
		}
		else if (id == "taskbar.logo")
		{
			left = Plate(new Border { Width = 18.0, Height = 18.0, Background = _pal.Ink, OpacityMask = StartLogo.Brush(32) });
		}
		else
		{
			left = Plate(new TextBlock { Text = ((char)(RowSigns.TryGetValue(id, out int sign) ? sign : page == "programs" ? 0xE9D9 : 0xE713)).ToString(), FontFamily = Glyphs, FontSize = 16.0, Foreground = _pal.Ink2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
		}
		double width = page == "programs" ? 34.0 : PictureWidth;
		if (left is Border plate)
		{
			plate.Width = width;
			plate.Height = page == "programs" ? 34.0 : PictureHeight;
		}
		left.Margin = new Thickness(12.0, 0.0, 0.0, 0.0);
		left.VerticalAlignment = VerticalAlignment.Center;
		shell.ColumnDefinitions.Insert(0, new ColumnDefinition { Width = new GridLength(width + 12.0) });
		foreach (UIElement child in shell.Children)
		{
			Grid.SetColumn(child, Grid.GetColumn(child) + 1);
		}
		shell.Children.Add(left);   // (last: the words stay the first child of a row)
		shell.Height = Math.Max(RowH2, PictureRow);
	}

	private Border Plate(UIElement sign) => new Border
	{
		Child = sign,
		Background = new SolidColorBrush(Color.FromArgb(14, _pal.Ink is SolidColorBrush b ? b.Color.R : (byte)0, _pal.Ink is SolidColorBrush g ? g.Color.G : (byte)0, _pal.Ink is SolidColorBrush h ? h.Color.B : (byte)0)),
		CornerRadius = new CornerRadius(Look.Premium ? 5.0 : 0.0),
		IsHitTestVisible = false
	};

	private FrameworkElement Picture(string id, Grid shell, Func<Scene, int, Scene> make)
	{
		if (_shotsGen != _buildGen)
		{
			_shots.Clear();
			_shotsGen = _buildGen;
		}
		Func<int> chosen = () => 0;
		FrameworkElement? control = shell.Children.OfType<FrameworkElement>().FirstOrDefault(c => Grid.GetColumn(c) == 1) ?? shell.Children.OfType<ToggleButton>().FirstOrDefault();
		switch (control)
		{
		case ComboBox list:
			chosen = () => Math.Max(0, list.SelectedIndex);
			list.SelectionChanged += delegate { ShotsLater(); };
			SceneChoice.SetScenes(list, i => make(Scene.Of(SettingsStore.FastSnapshot), i));
			SceneChoice.SetAccent(list, _pal.ToggleOnColor);
			list.ItemTemplateSelector = SceneChoice.Selector;
			list.MaxDropDownHeight = 420.0;
			break;
		case ToggleButton toggle:
			chosen = () => toggle.IsChecked == true ? 1 : 0;
			toggle.Checked += delegate { ShotsLater(); };
			toggle.Unchecked += delegate { ShotsLater(); };
			break;
		case not null:
			List<RadioButton> words = control is ButtonBase ? new List<RadioButton>() : Descendants<RadioButton>(control).ToList();
			Slider? slider = words.Count == 0 && control is not ButtonBase ? Descendants<Slider>(control).FirstOrDefault() : null;
			if (words.Count > 0)
			{
				chosen = () => Math.Max(0, words.FindIndex(w => w.IsChecked == true));
				words.ForEach(w => w.Checked += delegate { ShotsLater(); });
			}
			else if (slider != null)
			{
				chosen = () => (int)Math.Round(slider.Value);
				slider.ValueChanged += delegate { ShotsLater(); };
			}
			break;
		}
		Scene now = Made(make, chosen());
		SceneView view = new SceneView(now, PictureWidth, _pal.ToggleOnColor, Look.Premium ? 5.0 : 0.0) { Tag = id };
		_shots.Add(new Shot { View = view, Make = make, Chosen = chosen });
		return view;
	}

	private static Scene Made(Func<Scene, int, Scene> make, int chosen)
	{
		try
		{
			return make(Scene.Of(SettingsStore.FastSnapshot), chosen);
		}
		catch (Exception ex)
		{
			Logger.Log("PC settings picture: " + ex.Message);
			return Scene.Of(SettingsStore.FastSnapshot);
		}
	}

	// A change is kept first; then every picture follows it, since a dock at the left is at the left in all of them.
	private void ShotsLater()
	{
		if (_shotsLater)
		{
			return;
		}
		_shotsLater = true;
		Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate
		{
			_shotsLater = false;
			if (_shotsGen == _buildGen)
			{
				foreach (Shot s in _shots)
				{
					s.View.Show(Made(s.Make, s.Chosen()));
				}
			}
		});
	}
}

// One line of an open list: its picture and its words.
internal sealed class SceneChoice : StackPanel
{
	private static readonly DependencyProperty ScenesProperty = DependencyProperty.RegisterAttached("Scenes", typeof(Func<int, Scene>), typeof(SceneChoice), new PropertyMetadata(null));

	private static readonly DependencyProperty AccentProperty = DependencyProperty.RegisterAttached("Accent", typeof(Color), typeof(SceneChoice), new PropertyMetadata(Colors.Gray));

	internal static void SetScenes(DependencyObject o, Func<int, Scene> scenes) => o.SetValue(ScenesProperty, scenes);

	internal static void SetAccent(DependencyObject o, Color accent) => o.SetValue(AccentProperty, accent);

	internal static readonly DataTemplateSelector Selector = new Chooser();

	// (a selector and not a template: the closed box shows the words alone)
	private sealed class Chooser : DataTemplateSelector
	{
		private DataTemplate? _line;

		public override DataTemplate SelectTemplate(object item, DependencyObject container)
		{
			if (_line == null)
			{
				_line = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(SceneChoice)) };
				_line.Seal();
			}
			return _line;
		}
	}

	public SceneChoice()
	{
		Orientation = Orientation.Horizontal;
		Loaded += delegate { Fill(); };
	}

	private void Fill()
	{
		if (Children.Count > 0)
		{
			return;
		}
		DependencyObject? up = this;
		while (up != null && up is not ComboBoxItem)
		{
			up = VisualTreeHelper.GetParent(up);
		}
		if (up is not ComboBoxItem line || ItemsControl.ItemsControlFromItemContainer(line) is not ComboBox list)
		{
			return;
		}
		int i = list.ItemContainerGenerator.IndexFromContainer(line);
		if (list.GetValue(ScenesProperty) is Func<int, Scene> scenes && i >= 0)
		{
			try
			{
				Children.Add(new SceneView(scenes(i), 62.0, (Color)list.GetValue(AccentProperty), Look.Premium ? 5.0 : 0.0) { Margin = new Thickness(0.0, 1.0, 10.0, 1.0) });
			}
			catch (Exception ex)
			{
				Logger.Log("PC settings picture: " + ex.Message);
			}
		}
		Children.Add(new TextBlock { Text = DataContext?.ToString() ?? "", VerticalAlignment = VerticalAlignment.Center });
	}
}
