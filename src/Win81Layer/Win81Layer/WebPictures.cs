#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// The launcher's own collection of desktop pictures: drawn for it, 3840 x 2160, beside those of Windows in C:\Windows\Web. A
// list next to them says what each is called, which group it belongs to and which styles it goes with. Nothing here ever sets one
// by itself.
internal static class WebPictures
{
	internal sealed record Item(string File, string Name, string Group, string[] Styles, bool Dark)
	{
		internal string Path => System.IO.Path.Combine(Folder, File);
	}

	internal static string? FolderForTest;

	internal static string Folder => FolderForTest ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Web", "Alchemy");

	internal static readonly string[] Groups = { "Landscapes", "Sea and sky", "City", "Light and glass", "Shapes", "Classic" };

	internal static bool IsOurs(string? path) => !string.IsNullOrEmpty(path) && path.StartsWith(Folder + "\\", StringComparison.OrdinalIgnoreCase);

	// Only names of files in that folder, whatever the list says.
	internal static Item[] All()
	{
		try
		{
			string list = System.IO.Path.Combine(Folder, "pictures.json");
			if (!File.Exists(list))
			{
				return Array.Empty<Item>();
			}
			Item[] all = JsonSerializer.Deserialize<Item[]>(File.ReadAllText(list), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? Array.Empty<Item>();
			return all.Where(i => i != null && !string.IsNullOrWhiteSpace(i.File) && i.File == System.IO.Path.GetFileName(i.File) && !string.IsNullOrWhiteSpace(i.Name) && File.Exists(i.Path))
				.Select(i => i with { Group = Groups.Contains(i.Group) ? i.Group : Groups[^1], Styles = i.Styles ?? Array.Empty<string>() }).ToArray();
		}
		catch (Exception ex)
		{
			Logger.Log("Desktop pictures: the list cannot be read: " + ex.Message);
			return Array.Empty<Item>();
		}
	}

	// Those that go with a style, the light ones first by day.
	internal static IEnumerable<Item> For(IEnumerable<Item> all, StyleKind kind, bool dark) => all.Where(i => i.Styles.Contains(kind.ToString(), StringComparer.OrdinalIgnoreCase)).OrderBy(i => i.Dark == dark ? 0 : 1);
}

public partial class PcSettingsWindow
{
	private static string StyleName(StyleKind kind) => kind switch { StyleKind.Mac => "macOS", StyleKind.Windows81 => "Windows 8.1", StyleKind.Windows7 => "Windows 7", _ => "Windows 11" };

	private ScrollViewer PicturesPage()
	{
		Pg pg = new Pg(this, "appearance/pictures");
		WebPictures.Item[] all = WebPictures.All();
		System.Drawing.Rectangle[] screens = SettingsStore.ReadOnlyDiagnostics ? Array.Empty<System.Drawing.Rectangle>() : System.Windows.Forms.Screen.AllScreens.OrderByDescending(s => s.Primary).Select(s => s.Bounds).ToArray();
		string[] shown = screens.Select(r => DesktopWallpaperApi.PathAt(r, there: false) ?? "").ToArray();
		TextBlock said = new TextBlock { FontFamily = SegoeUi, FontSize = 12.0, Foreground = _pal.Ink2, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
		said.Text = "Nothing changes until you choose one, and your own picture can be put back." + (screens.Length > 1 ? " A right-click sets one screen only." : "");
		AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
		List<Panel> sets = new List<Panel>();
		Button back = null!;
		void Work(Func<string> what)
		{
			sets.ForEach(p => p.IsEnabled = false);
			back.IsEnabled = false;
			said.Text = "One moment";
			Task.Run(delegate
			{
				string how;
				try
				{
					how = what();
				}
				catch (Exception ex)
				{
					how = ex.Message;
				}
				Dispatcher.BeginInvoke((Action)delegate
				{
					TaskbarWindow.RaiseTaskbarColorChanged();
					if (how.Length == 0)
					{
						RebuildCurrentPage();
					}
					else
					{
						sets.ForEach(p => p.IsEnabled = true);
						back.IsEnabled = true;
						said.Text = how;
					}
				});
			});
		}
		back = HubButton("Put my picture back", delegate { Work(OwnArt.PutBack); });
		back.Visibility = OwnArt.CanPutBack && !SeasonalTheme.OwnsDesktopWallpaper && shown.Any(OwnArt.IsOurs) ? Visibility.Visible : Visibility.Collapsed;
		back.VerticalAlignment = VerticalAlignment.Center;
		back.Margin = new Thickness(12.0, 0.0, 0.0, 0.0);
		DockPanel top = new DockPanel();
		DockPanel.SetDock(back, Dock.Right);
		top.Children.Add(back);
		top.Children.Add(said);
		pg.Add(CustomRow("appearance.pictures.all", top, new Thickness(12.0, 10.0, 12.0, 10.0)));

		StackPanel Set(string? id = null)
		{
			StackPanel host = new StackPanel();
			WrapPanel tiles = new WrapPanel { Margin = new Thickness(0.0, 0.0, -12.0, -10.0) };   // (the last of a row ends where the card does)
			sets.Add(tiles);
			host.Children.Add(tiles);
			host.SizeChanged += (_, e) =>
			{
				if (!e.WidthChanged)
				{
					return;
				}
				double room = e.NewSize.Width + 12.0;
				int across = Math.Max(1, (int)(room / 184.0));
				double wide = Math.Floor(room / across) - 18.0;
				foreach (Button b in tiles.Children)
				{
					if (b.Tag is Border ground)
					{
						(ground.Width, ground.Height) = (wide, Math.Round(wide * 9.0 / 16.0));
					}
				}
			};
			pg.Add(CustomRow(id, host));
			return host;
		}
		void Tile(StackPanel host, string name, bool chosen, Action click, Func<BitmapSource?> picture, Action<ContextMenu>? menu = null)
		{
			Border ground = new Border { Width = 166.0, Height = 166.0 * 9.0 / 16.0, CornerRadius = new CornerRadius(Look.Premium ? 7.0 : 0.0), Background = _pal.Field };
			Button tile = PictureTile(ground, name, "Set as the desktop picture", chosen);
			tile.Tag = ground;
			tile.Margin = new Thickness(0.0, 0.0, 12.0, 12.0);
			tile.Click += delegate { click(); };
			if (menu != null)
			{
				tile.ContextMenuOpening += delegate(object _, ContextMenuEventArgs e)
				{
					e.Handled = true;
					ContextMenu list = new ContextMenu { PlacementTarget = tile, Placement = e.CursorLeft < 0.0 ? System.Windows.Controls.Primitives.PlacementMode.Bottom : System.Windows.Controls.Primitives.PlacementMode.MousePoint, Style = (Style)Application.Current.Resources["Win81ContextMenu"] };
					menu(list);
					list.IsOpen = true;
				};
				tile.ContextMenu = new ContextMenu();
			}
			((Panel)host.Children[0]).Children.Add(tile);
			ReadAsync(picture, delegate(BitmapSource? b)
			{
				if (b != null)
				{
					ground.Background = new ImageBrush(b) { Stretch = Stretch.UniformToFill };
				}
			});
		}
		int px = DevicePixels(200.0), py = px * 9 / 16;
		void Fill(StackPanel host, IEnumerable<WebPictures.Item> items)
		{
			foreach (WebPictures.Item item in items)
			{
				Tile(host, item.Name, shown.Contains(item.Path, StringComparer.OrdinalIgnoreCase), () => Work(() => OwnArt.SetFile(item.Path)), () => Thumb(item.Path, px), screens.Length < 2 ? null : delegate(ContextMenu m)
				{
					m.Items.Add(TaskbarContextMenu.Leaf("Set on every screen", () => Work(() => OwnArt.SetFile(item.Path))));
					m.Items.Add(new Separator());
					for (int i = 0; i < screens.Length; i++)
					{
						System.Drawing.Rectangle at = screens[i];
						m.Items.Add(TaskbarContextMenu.Leaf(i == 0 ? "Only on the main screen" : screens.Length == 2 ? "Only on the second screen" : $"Only on screen {i + 1}", () => Work(() => OwnArt.SetFile(item.Path, at))));
					}
				});
			}
		}
		if (all.Length > 0)
		{
			StyleKind kind = ShellStyle.Now;
			WebPictures.Item[] near = WebPictures.For(all, kind, ShellTheme.IsDark).Take(6).ToArray();
			if (near.Length > 0)
			{
				pg.Header("Goes with the " + StyleName(kind) + " style");
				Fill(Set(), near);
			}
			foreach (string group in WebPictures.Groups)
			{
				WebPictures.Item[] rest = all.Where(i => i.Group == group && !near.Contains(i)).ToArray();
				if (rest.Length > 0)
				{
					pg.Header(group);
					Fill(Set(), rest);
				}
			}
		}
		pg.Header("Worked out for this screen");
		StackPanel made = Set();
		foreach (OwnArt.Art art in OwnArt.All)
		{
			Tile(made, art.Name, shown.Any(p => OwnArt.IsMade(p) && System.IO.Path.GetFileName(p).StartsWith(art.Id + "-", StringComparison.OrdinalIgnoreCase)), () => Work(() => OwnArt.Set(art)), () => OwnArt.Picture(art, px, py));
		}
		pg.Footnote("The last ones are worked out for the size of your screen in a moment and take no space until you choose one. " + (all.Length > 0 ? "The others are in " + WebPictures.Folder + "." : ""));
		return pg.Done();
	}
}
