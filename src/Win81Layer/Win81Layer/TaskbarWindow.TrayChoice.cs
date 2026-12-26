#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// One app with an icon beside the clock, for the lists the user chooses from.
internal sealed record TrayApp(string Key, string Name, ImageSource? Image, bool OnBar);

// Which apps keep their icon on the bar and which wait behind the arrow. The three ways to choose (dragging an icon, the
// arrow's right-click list, PC settings) all end here.
internal static class TrayChoice
{
	internal static bool Behind(AppSettings s, string app, bool fromOverflow) =>
		!s.TrayForceShown.Contains(app) && (s.TrayForceHidden.Contains(app) || fromOverflow || TaskbarWindow.TrayQuiet(s));

	internal static void Save(string app, bool onBar) => Write(delegate(AppSettings s)
	{
		s.TrayForceShown.RemoveAll(k => k == app);
		s.TrayForceHidden.RemoveAll(k => k == app);
		(onBar ? s.TrayForceShown : s.TrayForceHidden).Add(app);
	});

	// A test changes its own copy of the settings, never the saved ones.
	internal static void Write(Action<AppSettings> change)
	{
		if (!SettingsStore.ReadOnlyDiagnostics)
		{
			SettingsStore.Update(change);
		}
		else if (SettingsStore.DiagnosticsOverride is AppSettings own)
		{
			change(own);
		}
	}

	private static readonly Dictionary<string, string> Names = new Dictionary<string, string>();

	// The program's own name for itself ("Google Drive"), read once per app; its file name until that can be read.
	// The icon's tooltip is no name: it carries states and account addresses.
	internal static string NameOf(TrayAppIcon a)
	{
		if (a.IsAudioSwitcher)
		{
			return "Sound output";
		}
		if (Names.TryGetValue(a.StableKey, out string? known))
		{
			return known;
		}
		try
		{
			string? exe = a.OwnerHwnd != IntPtr.Zero ? WindowList.GetExePath(a.OwnerHwnd) : a.ExecutablePath;
			string? name = string.IsNullOrEmpty(exe) ? null : FileVersionInfo.GetVersionInfo(exe).FileDescription?.Trim();
			if (!string.IsNullOrEmpty(name))
			{
				return Names[a.StableKey] = name;
			}
		}
		catch
		{
		}
		return a.StableKey;
	}
}

public partial class TaskbarWindow
{
	// The bar that shows the apps' icons (the primary one).
	private static TaskbarWindow? _trayBar;

	// The apps that have an icon now, by name.
	internal static List<TrayApp> TrayApps() => _trayBar?.ListTrayApps() ?? new List<TrayApp>();

	internal static void ChooseTrayApp(string app, bool onBar)
	{
		if (_trayBar != null)
		{
			_trayBar.PlaceTrayApp(app, onBar);
		}
		else
		{
			TrayChoice.Save(app, onBar);
		}
	}

	private List<TrayApp> ListTrayApps()
	{
		AppSettings s = SettingsStore.Current;
		int px = (int)Math.Round(16.0 * VisualTreeHelper.GetDpi(this).DpiScaleX);
		return _appIcons.Concat(_overflowIcons)
			.Where(a => a.HostElement == null && a.StableKey.Length > 0)
			.GroupBy(a => a.StableKey)
			.Select(g => g.First())
			.Select(a => new TrayApp(a.StableKey, TrayChoice.NameOf(a), a.RawImage == null ? a.Image : TrayIconFit.Fit(a.RawImage, px), !TrayChoice.Behind(s, a.StableKey, a.FromOverflow)))
			.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
			.ToList();
	}

	// Saves the choice and moves every icon of the app at once (an app may have more than one).
	private void PlaceTrayApp(string app, bool onBar)
	{
		TrayChoice.Save(app, onBar);
		ObservableCollection<TrayAppIcon> from = onBar ? _overflowIcons : _appIcons;
		ObservableCollection<TrayAppIcon> to = onBar ? _appIcons : _overflowIcons;
		Dictionary<string, TrayAppIcon> fromKeys = onBar ? _overflowByKey : _appByKey;
		Dictionary<string, TrayAppIcon> toKeys = onBar ? _appByKey : _overflowByKey;
		foreach (TrayAppIcon a in from.Where(a => a.HostElement == null && a.StableKey == app).ToList())
		{
			from.Remove(a);
			fromKeys.Remove(a.Key);
			to.Add(a);
			toKeys[a.Key] = a;
		}
		if (onBar)
		{
			ApplySavedOrder(_appIcons, SettingsStore.Current.TrayOrder);
		}
		ShowTrayArrow(moved: true);
	}

	private void ShowTrayArrow(bool moved = false)
	{
		// (while an icon is dragged the arrow is always there: it is the place to drop one that should hide)
		OverflowChevron.Visibility = _overflowIcons.Count > 0 || _trayDragging ? Visibility.Visible : Visibility.Collapsed;
		if (_overflowIcons.Count == 0)
		{
			OverflowPopup.IsOpen = false;
		}
		else if (moved && OverflowPopup.IsOpen)
		{
			// the open list goes with its arrow
			Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
			{
				double x = OverflowPopup.HorizontalOffset;
				OverflowPopup.HorizontalOffset = x + 1.0;
				OverflowPopup.HorizontalOffset = x;
			}));
		}
	}

	// An icon from behind the arrow can be dropped anywhere on the bar; the lit slot beside the arrow shows that it can.
	private void ShowTrayDropPlaces(TrayAppIcon? dragged)
	{
		TrayDropSlot.Visibility = dragged != null && _overflowIcons.Contains(dragged) ? Visibility.Visible : Visibility.Collapsed;
		ShowTrayArrow(moved: dragged == null);
	}

	private static TrayAppIcon? DraggedTrayIcon(System.Windows.DragEventArgs e) =>
		e.Data.GetDataPresent("Win81TrayIcon") ? e.Data.GetData("Win81TrayIcon") as TrayAppIcon : null;

	// Dropped on the bar but on no other tray icon: one from behind the arrow stays on the bar from now on, the last of its
	// row. One that was on the bar already keeps its place.
	private bool DropTrayIconOnBar(System.Windows.DragEventArgs e)
	{
		if (DraggedTrayIcon(e) is not TrayAppIcon dragged)
		{
			return false;
		}
		e.Handled = true;
		if (_overflowIcons.Contains(dragged))
		{
			PlaceTrayApp(dragged.StableKey, onBar: true);
			int at = _appIcons.IndexOf(dragged);
			if (at >= 0 && at != _appIcons.Count - 1)
			{
				_appIcons.Move(at, _appIcons.Count - 1);
			}
			SaveTrayOrder();
		}
		return true;
	}

	// The settings window shows the same choices.
	private static void RefreshTrayChoices()
	{
		foreach (PcSettingsWindow w in Application.Current.Windows.OfType<PcSettingsWindow>().ToList())
		{
			w.RefreshIfShowing("taskbar");
		}
	}

	private void OnOverflowChevronRightClick(object sender, MouseButtonEventArgs e)
	{
		e.Handled = true;
		OverflowPopup.IsOpen = false;
		CloseOpenContextMenu();
		ContextMenu menu = BuildTrayMenu();
		menu.PlacementTarget = OverflowChevron;
		menu.Placement = BarPopupPlacement();
		OpenTrackedMenu(menu);
	}

	// A switch for every app with an icon. The menu stays open, so several can be set at once.
	private ContextMenu BuildTrayMenu()
	{
		ContextMenu menu = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"] };
		TaskbarContextMenu.ApplyTheme(menu);
		menu.Items.Add(TaskbarContextMenu.Caption("Show on the taskbar"));
		foreach (TrayApp app in ListTrayApps())
		{
			MenuItem item = TaskbarContextMenu.Check(app.Name.Replace("_", "__"), app.OnBar, delegate(bool on)
			{
				PlaceTrayApp(app.Key, on);
				RefreshTrayChoices();
			});
			item.StaysOpenOnClick = true;
			item.Icon = new Image { Source = app.Image, Width = 16.0, Height = 16.0 };
			menu.Items.Add(item);
		}
		menu.Items.Add(TaskbarContextMenu.Sep());
		menu.Items.Add(TaskbarContextMenu.Leaf("Taskbar settings", 0xE90F, delegate { TaskbarContextMenu.OpenTaskbarProperties?.Invoke(); }));
		return menu;
	}
}

// QA (--looktest): the ways to choose, with made-up apps on a bar off the screens. The drops are real drop events raised
// where the mouse would let go, so the markup's own handlers run.
public partial class TaskbarWindow
{
	internal void QaTrayIcons(params string[] exes) => ApplyTrayInfos(exes.Select((exe, i) => new TrayIconInfo
	{
		Id = (uint)(i + 1), ExecutablePath = exe, Image = AppInventory.LoadIcon(exe, 32), Tooltip = "state of " + i
	}).ToList());

	internal ContextMenu QaTrayMenu() => BuildTrayMenu();

	internal (bool Ok, string Note) QaTrayChoice(double width, string png)
	{
		List<string> bad = new List<string>();
		AppSettings s = SettingsStore.DiagnosticsOverride!;
		(string habit, List<string> shown, List<string> hidden, List<string> order) = (s.TrayAppIcons, s.TrayForceShown, s.TrayForceHidden, s.TrayOrder);
		FrameworkElement root = (FrameworkElement)Content;
		void Lay()
		{
			for (int pass = 0; pass < 3; pass++)
			{
				root.Measure(new Size(width, HeightPx));
				root.Arrange(new Rect(0.0, 0.0, width, HeightPx));
				root.UpdateLayout();
				ReflowAppStrip();
			}
			root.UpdateLayout();
		}
		string Bar() => string.Join(",", _appIcons.Select(a => a.StableKey.ToLowerInvariant()));
		string Behind() => string.Join(",", _overflowIcons.Select(a => a.StableKey.ToLowerInvariant()));
		void Is(string step, string bar, string behind)
		{
			if (Bar() != bar || Behind() != behind)
			{
				bad.Add($"{step}: bar={Bar()} behind={Behind()}");
			}
		}
		TrayAppIcon Icon(string app) => _appIcons.Concat(_overflowIcons).First(a => a.StableKey.Equals(app, StringComparison.OrdinalIgnoreCase));
		System.Windows.DragDropEffects Drag(string app, UIElement over, RoutedEvent what)
		{
			System.Windows.DragEventArgs e = (System.Windows.DragEventArgs)Activator.CreateInstance(typeof(System.Windows.DragEventArgs), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
				new object[] { new System.Windows.DataObject("Win81TrayIcon", Icon(app)), DragDropKeyStates.None, System.Windows.DragDropEffects.Move, over, new Point(1.0, 1.0) }, null)!;
			e.RoutedEvent = what;
			e.Effects = System.Windows.DragDropEffects.None;
			over.RaiseEvent(e);
			return e.Handled ? e.Effects : System.Windows.DragDropEffects.None;
		}
		void Drop(string app, UIElement over) => Drag(app, over, DragDrop.DropEvent);
		try
		{
			(s.TrayAppIcons, s.TrayForceShown, s.TrayForceHidden, s.TrayOrder) = ("Hidden", new List<string>(), new List<string>(), new List<string>());
			string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
			string[] exes = { win + "\\System32\\notepad.exe", win + "\\regedit.exe", win + "\\System32\\charmap.exe" };
			QaTrayIcons(exes);
			Lay();
			Is("start", "", "notepad,regedit,charmap");
			double narrow = TrayRoot.ActualWidth;

			// the first icon out of the arrow: there is a lit place for it, and the whole bar takes it
			_trayDragging = true;
			ShowTrayDropPlaces(Icon("notepad"));
			Lay();
			Rect slot = TrayDropSlot.TransformToAncestor(root).TransformBounds(new Rect(TrayDropSlot.RenderSize));
			if (TrayDropSlot.ActualWidth < 24.0 || TrayRoot.ActualWidth < narrow + 24.0)
			{
				bad.Add($"no place to drop the first icon: {slot}");
			}
			System.Windows.Media.Imaging.RenderTargetBitmap rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)width, (int)HeightPx, 96.0, 96.0, PixelFormats.Pbgra32);
			rtb.Render(root);
			foreach (UIElement over in new UIElement[] { TrayDropSlot, ClockPanel, NetButton, StartButton, TrayAppHost, OverflowChevron, (UIElement)OverflowPopup.Child })
			{
				if (Drag("notepad", over, DragDrop.DragOverEvent) != System.Windows.DragDropEffects.Move)
				{
					bad.Add("refused over " + ((over as FrameworkElement)?.Name ?? over.GetType().Name));
				}
			}
			Drop("notepad", TrayDropSlot);
			_trayDragging = false;
			ShowTrayDropPlaces(null);
			Lay();
			Is("slot", "notepad", "regedit,charmap");
			Drop("charmap", ClockPanel);
			Is("clock", "notepad,charmap", "regedit");
			Drop("regedit", (UIElement)OverflowPopup.Child);
			Is("back in the list", "notepad,charmap", "regedit");
			Drop("notepad", StartButton);
			Is("from bar to bar", "notepad,charmap", "regedit");

			// the choice outlives a new look at the icons, and a restart of the apps in another order
			QaTrayIcons();
			QaTrayIcons(exes.Reverse().ToArray());
			Is("apps again", "notepad,charmap", "regedit");
			Drop("notepad", (UIElement)OverflowPopup.Child);
			Is("into the list", "charmap", "regedit,notepad");
			Drop("charmap", OverflowChevron);
			Is("onto the arrow", "", "regedit,notepad,charmap");

			// the switches of the menu and of PC settings
			ContextMenu menu = BuildTrayMenu();
			List<MenuItem> rows = menu.Items.OfType<MenuItem>().Where(m => m.IsCheckable).ToList();
			if (rows.Count != 3 || rows.Any(m => m.IsChecked || !m.StaysOpenOnClick || m.Icon is not Image { Source: not null }))
			{
				bad.Add("menu rows: " + string.Join(",", rows.Select(m => m.Header + "=" + m.IsChecked)));
			}
			foreach (TrayApp app in TrayApps())
			{
				ChooseTrayApp(app.Key, onBar: true);
			}
			if (_overflowIcons.Count != 0 || _appIcons.Count != 3 || OverflowChevron.Visibility != Visibility.Collapsed || TrayApps().Any(a => !a.OnBar))
			{
				bad.Add($"all on the bar: bar={Bar()} behind={Behind()} arrow={OverflowChevron.Visibility}");
			}
			_trayDragging = true;
			ShowTrayDropPlaces(Icon("regedit"));
			if (OverflowChevron.Visibility != Visibility.Visible || TrayDropSlot.Visibility != Visibility.Collapsed)
			{
				bad.Add("no arrow to hide an icon in");
			}
			_trayDragging = false;
			ShowTrayDropPlaces(null);
			ChooseTrayApp(Icon("regedit").StableKey, onBar: false);
			s.TrayAppIcons = "All";
			QaTrayIcons(exes);
			if (Behind() != "regedit" || s.TrayForceShown.Count != 2 || s.TrayForceHidden.Count != 1)
			{
				bad.Add($"own choice against the habit: bar={Bar()} behind={Behind()} shown={s.TrayForceShown.Count} hidden={s.TrayForceHidden.Count}");
			}
			Lay();
			System.Windows.Media.Imaging.RenderTargetBitmap after = new System.Windows.Media.Imaging.RenderTargetBitmap((int)width, (int)HeightPx, 96.0, 96.0, PixelFormats.Pbgra32);
			after.Render(root);
			DrawingVisual two = new DrawingVisual();
			using (DrawingContext dc = two.RenderOpen())
			{
				dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x10, 0x18, 0x30)), null, new Rect(0.0, 0.0, 600.0, HeightPx * 2.0));
				dc.DrawImage(rtb, new Rect(600.0 - width, 0.0, width, HeightPx));
				dc.DrawImage(after, new Rect(600.0 - width, HeightPx, width, HeightPx));
			}
			System.Windows.Media.Imaging.RenderTargetBitmap sheet = new System.Windows.Media.Imaging.RenderTargetBitmap(600, (int)HeightPx * 2, 96.0, 96.0, PixelFormats.Pbgra32);
			sheet.Render(two);
			System.Windows.Media.Imaging.PngBitmapEncoder enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
			enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(sheet));
			using System.IO.FileStream fs = System.IO.File.Create(png);
			enc.Save(fs);
		}
		catch (Exception ex)
		{
			bad.Add(ex.GetType().Name + ": " + ex.Message);
		}
		finally
		{
			_trayDragging = false;
			(s.TrayAppIcons, s.TrayForceShown, s.TrayForceHidden, s.TrayOrder) = (habit, shown, hidden, order);
		}
		return (bad.Count == 0, bad.Count == 0 ? "drag, arrow list, switches" : string.Join(" ; ", bad));
	}
}
