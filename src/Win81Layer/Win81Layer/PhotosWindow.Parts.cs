#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Win81Layer;

// What one sees around the picture.
internal sealed partial class PhotosWindow
{
	private const double DetailsWide = 264.0, Gap12 = 12.0, BarFoot = 52.0;

	// Panes that float over the ground, or panes that are docked to the edges (Windows 8.1 and 7).
	private bool Floats => Kind is StyleKind.Mac or StyleKind.Windows11;

	private double StripHigh => PhotosStrip.High + (Floats ? 2.0 + Gap12 : 1.0);

	private double DetailsTake => DetailsWide + (Floats ? Gap12 : 0.0);

	private Grid? _view, _viewAt;       // the picture and what lies over it; where it is when the window is not full screen

	private PhotosGround? _ground;

	private PhotosGlass _glass = null!, _black = null!;

	private PhotosFlip? _back, _on;

	private PhotosStrip? _strip;

	private Border? _troubleCard, _noteCard, _veil, _fullBar, _saysAt;

	private PhotosRise? _fullRise, _noteRise;

	private PhotosKey? _showKey;

	private PhotosKey[] _balls = Array.Empty<PhotosKey>();   // the three in the foot of Windows 7

	private TextBlock? _fullAt;

	private UIElement? _zoomKeys;

	private TextBlock? _troubleText;

	private StackPanel? _detailRows;

	private FilesButton? _percent;

	private FilesButton? _save;

	private string? _trouble;

	// What of the stage belongs to other things: the whole picture has the rest, with the same gap on all sides.
	private Thickness Edges()
	{
		if (_full.On)
		{
			return default;
		}
		double top = Gap12 + (Mac ? 42.0 : 0.0), right = Gap12, bottom = Gap12 + (Kind == StyleKind.Windows7 ? BarFoot : 0.0);
		if (_crop != null)
		{
			return new Thickness(Gap12 + 14.0, top + 8.0, Gap12 + 14.0, _cropHigh + 2.0 * Gap12 + 8.0);
		}
		return new Thickness(Gap12, top, right + (_details ? DetailsTake : 0.0), bottom + (_strips ? StripHigh : 0.0));
	}

	// The room has changed: the picture goes to its new place, and what floats over it keeps its distance.
	private void Lays(bool atOnce = false)
	{
		Thickness e = Edges();
		_stage.Corner = _full.On || L.Pal.HighContrast ? 0.0 : Kind switch { StyleKind.Mac => 12.0, StyleKind.Windows11 => 8.0, StyleKind.Windows7 => 3.0, _ => 0.0 };
		_stage.Edges(e, atOnce);
		if (_back == null)
		{
			return;
		}
		double side = _full.On ? 24.0 : Gap12;
		Sides();
		if (_foot != null)
		{
			_foot.Visibility = _crop != null ? Visibility.Hidden : Visibility.Visible;
		}
		_noteCard!.Margin = new Thickness(e.Left + side, 0.0, e.Right + side, (_full.On ? 84.0 : e.Bottom) + Gap12);
		_troubleCard!.Margin = e;
		if (_saysAt != null)
		{
			_saysAt.Margin = new Thickness(16.0, 0.0, 16.0, _full.On ? 92.0 : e.Bottom + Gap12);
		}
		if (_stripAt is FrameworkElement s)
		{
			s.Margin = Floats ? new Thickness(Gap12, 0.0, e.Right, Gap12) : new Thickness(0.0, 0.0, _details ? DetailsWide : 0.0, Kind == StyleKind.Windows7 ? BarFoot : 0.0);
		}
	}

	// The arrows stand as far from the edge of the window as the picture's gap is wide twice; where the picture's own edge would
	// run through them they stand on the picture or, if there is room enough, beside it.
	private void Sides()
	{
		if (_back == null || _back.QaSeen || _on!.QaSeen && _stage.Moving)
		{
			return;   // (they do not move under the pointer)
		}
		Thickness e = _stage.Edge;
		double least = _full.On ? 24.0 : Gap12, side = least;
		if (_stage.Sheet != null && _stage.Lies is { IsEmpty: false } l)
		{
			double gap = l.Left - e.Left;
			side = gap <= 0.5 || gap >= least + PhotosFlip.Wide + 4.0 ? least : gap + (_full.On ? 24.0 : Gap12);
		}
		side = Math.Round(Math.Min(side, Math.Max(least, (_stage.ActualWidth - e.Left - e.Right) / 2.0 - PhotosFlip.Wide - 4.0)));
		(Thickness a, Thickness b) = (new Thickness(e.Left + side, e.Top, 0.0, e.Bottom), new Thickness(0.0, e.Top, e.Right + side, e.Bottom));
		if (_back.Margin != a || _on!.Margin != b)
		{
			(_back.Margin, _on!.Margin) = (a, b);
		}
	}

	private Border? _foot;

	protected override void Fill()
	{
		_strip?.Close();
		(_strip, _stripAt, _detailsAt, _detailRows) = (null, null, null, null);
		if (_crop != null)
		{
			EndCrop();
		}
		Loose(_stage);
		(_glass, _black) = (new PhotosGlass(L), new PhotosGlass(L, dark: true));
		_stage.PageDark = L.Dark || _full.On;
		_stage.PlateLight = Solid(0xF4F4F2);
		_stage.PlateDark = Solid(0x2B2A29);
		_stage.Manner(Mac);

		// ----- the bar
		FilesButton less = Act(0xE71F, "", "Smaller (Ctrl -)", () => _stage.By(0.8), () => _stage.Sheet != null);
		FilesButton more = Act(0xE8A3, "", "Larger (Ctrl +)", () => _stage.By(1.25), () => _stage.Sheet != null);
		_percent = Act(0, "100%", "Whole picture or its own size (Ctrl 0, Ctrl 1)", () => _stage.Toggle(new Point(_stage.ActualWidth / 2.0, _stage.ActualHeight / 2.0)), () => _stage.Sheet != null);
		_percent.Width = 56.0;
		FilesButton turn = Act(0xE7AD, "", "Turn to the right (R)\nTo the left: Shift + R", () => Rotate(1), () => _stage.Sheet != null);
		FilesButton crop = Act(0xE7A8, "", "Crop, straighten and resize (C)", Crop, () => _stage.Sheet != null, () => _crop != null);
		FilesButton delete = Act(0xE74D, "", "Delete (Del)", Delete, () => _at >= 0);
		FilesButton info = Act(0xE946, "", "Details (I)", Details, null, () => _details);
		FilesButton menu = ActMenu(0xE712, "", "More", More);
		_save = Act(0xE74E, "Save", "Save the turned picture (Ctrl S)", Save, () => CanSave, () => CanSave);
		_save.Visibility = Visibility.Collapsed;
		_save.Margin = new Thickness(0.0, 0.0, Mac ? 6.0 : 8.0, 0.0);
		UIElement zoom = _zoomKeys = Group(less, _percent, more), rest = Group(info, menu);
		_foot = null;
		_balls = Array.Empty<PhotosKey>();
		Tools.Children.Add(_save);
		if (Kind == StyleKind.Windows7)
		{
			// as its own viewer had them: the large round one in the middle of the foot, everything one does to a picture beside it
			Lead.Children.Add(crop);
			Tools.Children.Add(rest);
			FilesButton left = Act(0xE7A7, "", "Turn to the left (Shift + R)", () => Rotate(-1), () => _stage.Sheet != null);
			turn.Shows(0xE7A6, "");
			turn.Named("Turn to the right (R)");
			PhotosKey Ball(int sign, string name, Action act, double size, double high) => new PhotosKey(_glass, sign, "", name, act, size) { Size = high, Ball = true, IsEnabled = false, Margin = new Thickness(4.0, 0.0, 4.0, 0.0) };
			_balls = new[] { Ball(0xF8AC, "Previous (Left)", () => Go(-1), 30.0, 12.0), Ball(0xF5B0, "Slide show (F5)", Show_, 42.0, 17.0), Ball(0xF8AD, "Next (Right)", () => Go(1), 30.0, 12.0) };
			Grid parts = new Grid();
			parts.ColumnDefinitions.Add(new ColumnDefinition());
			parts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			parts.ColumnDefinitions.Add(new ColumnDefinition());
			StackPanel turns = Row(left, turn, Gap(), delete), goes = Row(_balls);
			((FrameworkElement)zoom).HorizontalAlignment = HorizontalAlignment.Right;
			((FrameworkElement)zoom).Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
			turns.Margin = new Thickness(12.0, 0.0, 0.0, 0.0);
			Grid.SetColumn(goes, 1);
			Grid.SetColumn(turns, 2);
			parts.Children.Add(zoom);
			parts.Children.Add(goes);
			parts.Children.Add(turns);
			_foot = new Border { Height = BarFoot, VerticalAlignment = VerticalAlignment.Bottom, Background = L.Glass ? _glass.Body : L.Bar, BorderBrush = L.FieldEdge, BorderThickness = new Thickness(0.0, 1.0, 0.0, 0.0), Child = parts };
		}
		else if (Kind == StyleKind.Windows81)
		{
			FilesButton back = Act(0xE76B, "", "Previous (Left)", () => Go(-1), () => _all.Count > 1), on = Act(0xE76C, "", "Next (Right)", () => Go(1), () => _all.Count > 1);
			Lead.Children.Add(back);
			Lead.Children.Add(on);
			Lead.Children.Add(Gap());
			Lead.Children.Add(Group(turn, crop, delete));
			Tools.Children.Add(zoom);
			Tools.Children.Add(Gap());
			Tools.Children.Add(rest);
		}
		else
		{
			Tools.Children.Add(zoom);
			Tools.Children.Add(Group(turn, crop, delete));
			Tools.Children.Add(rest);
			if (!Mac)
			{
				foreach (UIElement g in new[] { zoom, Tools.Children[2] })
				{
					((FrameworkElement)g).Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
				}
			}
		}

		// ----- the picture and what lies over it
		_back = new PhotosFlip(_glass, -1, "Previous", () => Go(-1)) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
		_on = new PhotosFlip(_glass, 1, "Next", () => Go(1)) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
		_view = new Grid { Background = Brushes.Transparent, ClipToBounds = true };
		_view.Children.Add(_stage);
		_view.Children.Add(_back);
		_view.Children.Add(_on);
		_view.Children.Add(_troubleCard = TroubleCard());
		_noteCard = _glass.Pane(null, new Thickness(18.0, 5.0, 6.0, 5.0), 20.0);
		(_noteCard.Visibility, _noteCard.VerticalAlignment, _noteCard.HorizontalAlignment) = (Visibility.Collapsed, VerticalAlignment.Bottom, HorizontalAlignment.Center);
		_noteRise = new PhotosRise(_noteCard, 0.0, 14.0);
		_view.Children.Add(_noteCard);
		_view.Children.Add(FullBar());
		_view.PreviewMouseMove += Over_;
		_view.MouseLeave += delegate
		{
			_back?.See(false);
			_on?.See(false);
		};
		_view.ContextMenuOpening += (_, e) => e.Handled = true;
		_view.MouseRightButtonUp += (_, e) =>
		{
			e.Handled = true;
			if (_crop == null)
			{
				ContextMenu m = More();
				m.PlacementTarget = _view;
				m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
				m.IsOpen = true;
			}
		};
		_viewAt = new Grid();

		_ground = new PhotosGround(L.Dark, flat: Kind == StyleKind.Windows81, L.Pal.HighContrast || L.Pal.Rest ? 0.0 : (L.Dark ? 0.42 : 0.50) * (Kind == StyleKind.Windows7 ? 0.8 : 1.0));
		_ground.Takes(_stage.Sheet?.Tones, atOnce: true);
		Host.Children.Add(_ground);
		Host.Children.Add(_viewAt);
		_veil = null;
		if (Mac && !L.Pal.HighContrast)
		{
			// where a large picture lies below the bar, the bar's signs stay as easy to read as before
			Color c = L.Dark ? Color.FromRgb(0x1C, 0x1A, 0x19) : Color.FromRgb(0xFB, 0xFA, 0xF8);
			LinearGradientBrush g = new LinearGradientBrush { StartPoint = new Point(0.0, 0.0), EndPoint = new Point(0.0, 1.0) };
			foreach ((double at, byte a) in new (double, byte)[] { (0.0, 0xE4), (0.45, 0xC0), (0.72, 0x62), (1.0, 0x00) })
			{
				g.GradientStops.Add(new GradientStop(Color.FromArgb(a, c.R, c.G, c.B), at));
			}
			g.Freeze();
			Host.Children.Add(_veil = new Border { Height = 84.0, VerticalAlignment = VerticalAlignment.Top, Background = g, IsHitTestVisible = false, Opacity = 0.0 });
		}
		if (_foot != null)
		{
			Host.Children.Add(_foot);
		}
		if (_strips)
		{
			PutStrip();
		}
		if (_details)
		{
			PutDetails();
		}
		if (!_full.On)
		{
			_viewAt.Children.Add(_view);
		}
		_dressed = true;
		Lays(atOnce: true);
		if (_trouble != null)
		{
			Trouble(_trouble);
		}
		Named();
		Percent();
		Narrow();
		if (_stage.Sheet is PhotosSheet s)
		{
			_stage.Put(s, QuartersOf(s.Path), again: true);
			if (_film?.Shown is { } runs)
			{
				_stage.PutFilm(runs);   // (it goes on: only what is around it is new)
			}
			_stage.Settle();
		}
	}

	// A small window keeps what cannot be reached another way; the size has the wheel and the keys.
	private void Narrow()
	{
		if (_zoomKeys != null && Kind != StyleKind.Windows7)
		{
			double w = ActualWidth > 0.0 ? ActualWidth : Width;
			_zoomKeys.Visibility = w < (Mac ? 600.0 : 640.0) ? Visibility.Collapsed : Visibility.Visible;
		}
	}

	protected override void OnRenderSizeChanged(SizeChangedInfo s)
	{
		base.OnRenderSizeChanged(s);
		Narrow();
		if (_crop != null && CropWide != _cropWide)
		{
			CropPanel();
			Lays(atOnce: true);
		}
	}

	private static SolidColorBrush Solid(int rgb)
	{
		SolidColorBrush b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
		b.Freeze();
		return b;
	}

	private UIElement Gap() => new Border { Width = 1.0, Height = 18.0, Background = L.Line, Margin = new Thickness(6.0, 0.0, 6.0, 0.0), VerticalAlignment = VerticalAlignment.Center };

	// The frame around the program has just been made. On a Mac the picture's page goes up behind the bar, which floats over it;
	// elsewhere the ground is glass where the window has glass, and the same quiet colour as the bar where it has none.
	protected override void OnContentChanged(object oldContent, object newContent)
	{
		base.OnContentChanged(oldContent, newContent);
		if (newContent is not Grid all || _view == null)
		{
			return;
		}
		_saysAt = all.Children.OfType<Border>().FirstOrDefault(b => Panel.GetZIndex(b) == 50);
		if (Mac)
		{
			Grid.SetRow(Host, 0);
			Grid.SetRowSpan(Host, 4);
			if (Tools.Parent is UIElement bar)
			{
				Panel.SetZIndex(bar, 2);
			}
			foreach (WindowButtons k in all.Children.OfType<WindowButtons>())
			{
				Panel.SetZIndex(k, 3);
			}
		}
		else
		{
			Brush ground = !L.Glass ? L.Kind == StyleKind.Windows7 ? L.Page : L.Bar : L.Kind == StyleKind.Windows11 ? L.Side : WindowGlass.Tint(L.Dark ? Color.FromRgb(0x24, 0x2C, 0x36) : Color.FromRgb(0xC4, 0xD8, 0xEE), L.Ink);
			foreach (Border b in all.Children.OfType<Border>())
			{
				if (Grid.GetRow(b) == 2 && b.Child == null && ReferenceEquals(b.Background, L.Page))
				{
					b.Background = ground;
				}
			}
		}
		_full.Cover(_view);   // (only when it fills the screen just now)
		Lays(atOnce: true);
	}

	// The picture has moved: what floats over it becomes thicker where it lies below.
	private void Placed()
	{
		_crop?.InvalidateVisual();
		if (_full.On || _stage.Sheet == null)
		{
			Thick(_veil, 0.0);
			return;
		}
		Rect l = _stage.Lies;
		Thick(_veil, Math.Clamp((46.0 - l.Top) / 24.0, 0.0, 1.0));
		if (_stripUnder != null)
		{
			Thick(_stripUnder, Math.Clamp((l.Bottom - (_stage.ActualHeight - StripHigh)) / 16.0, 0.0, 1.0));
		}
		if (_detailsUnder != null)
		{
			Thick(_detailsUnder, Math.Clamp((l.Right - (_stage.ActualWidth - DetailsTake)) / 16.0, 0.0, 1.0));
		}

		static void Thick(Border? b, double to)
		{
			if (b != null && Math.Abs(b.Opacity - to) > 0.003)
			{
				b.Opacity = to;
			}
		}
	}

	// A pane on the ground: thin glass while only the ground is behind it, thick glass (under) where a picture is.
	private (Grid Pane, Border? Under) Floating(UIElement inside, Thickness padding)
	{
		if (!Mac)
		{
			Grid one = new Grid();
			one.Children.Add(_glass.Pane(inside, padding));
			return (one, null);
		}
		Grid both = new Grid();
		Border under = _glass.Pane(null, default);
		(under.Opacity, under.BorderBrush) = (0.0, Brushes.Transparent);
		Border pane = Pane(inside, default);
		(pane.Padding, pane.CornerRadius) = (padding, new CornerRadius(_glass.Round));
		both.Children.Add(under);
		both.Children.Add(pane);
		return (both, under);
	}

	// What full screen has at its foot: it comes with the pointer and goes when that rests.
	private Border FullBar()
	{
		_fullAt = new TextBlock { FontFamily = L.Face.FontFamily, FontSize = 13.0, Foreground = _black.Ink2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14.0, 0.0, 10.0, 1.0) };
		Typography.SetNumeralAlignment(_fullAt, FontNumeralAlignment.Tabular);
		double size = Mac ? 36.0 : 34.0;
		_showKey = new PhotosKey(_black, 0xE768, "", "Slide show (F5)", ShowKey, size);
		StackPanel row = Row(
			_fullAt,
			new PhotosKey(_black, 0xE76B, "", "Previous (Left)", () => Go(-1), size) { Size = 13.0 },
			_showKey,
			new PhotosKey(_black, 0xE76C, "", "Next (Right)", () => Go(1), size) { Size = 13.0 },
			new Border { Width = 1.0, Height = 18.0, Background = _black.Track, Margin = new Thickness(8.0, 0.0, 8.0, 0.0) },
			new PhotosKey(_black, 0xE7AD, "", "Turn to the right (R)", () => Rotate(1), size),
			new PhotosKey(_black, 0xE74D, "", "Delete (Del)", Delete, size),
			new PhotosKey(_black, 0xE73F, "", "Leave full screen (Esc)", EndFull, size));
		_fullBar = _black.Pane(row, new Thickness(Mac ? 5.0 : 4.0), 24.0);
		(_fullBar.VerticalAlignment, _fullBar.HorizontalAlignment, _fullBar.Margin, _fullBar.Visibility) = (VerticalAlignment.Bottom, HorizontalAlignment.Center, new Thickness(0.0, 0.0, 0.0, 24.0), Visibility.Collapsed);
		_fullRise = new PhotosRise(_fullBar, 0.0, 16.0);
		return _fullBar;
	}

	private void ShowKey()
	{
		if (_show != null)
		{
			Pause();
		}
		else
		{
			Show_();
		}
		FullNow();
	}

	private void FullNow()
	{
		if (_fullAt != null)
		{
			_fullAt.Text = _at >= 0 && _all.Count > 0 ? (_at + 1).ToString("N0", CultureInfo.CurrentCulture) + " of " + _all.Count.ToString("N0", CultureInfo.CurrentCulture) : "";
		}
		if (_showKey != null)
		{
			bool runs = _show != null && (_show.IsEnabled || _showWaits);
			_showKey.Shows(runs ? 0xE769 : 0xE768, "");
			_showKey.Named(runs ? "Pause (Space)" : "Slide show (F5)");
		}
	}

	internal bool QaFullBar => _fullBar is { Visibility: Visibility.Visible } && _fullRise is { There: true };

	private void Named()
	{
		string name = Path.GetFileName(_path);
		Title = name.Length > 0 ? name : "Photos";
		if (!_dressed)
		{
			return;
		}
		FullNow();
		foreach (PhotosKey b in _balls)
		{
			b.IsEnabled = _all.Count > 1;
		}
		Heading.Inlines.Clear();
		Heading.Inlines.Add(new Run(Title));
		if (_all.Count > 1 && _at >= 0)
		{
			Heading.Inlines.Add(new Run("   " + (_at + 1).ToString("N0", CultureInfo.CurrentCulture) + " of " + _all.Count.ToString("N0", CultureInfo.CurrentCulture) + (_stage.Sheet is { Pages: > 1, Film: false } p && p.Path == _path ? ", page " + (p.Page + 1) + " of " + p.Pages : "")) { Foreground = L.Ink2, FontWeight = FontWeights.Normal, FontSize = 12.5 });
		}
	}

	private void Percent()
	{
		_percent?.Shows(0, _stage.Sheet == null ? "\u2013" : Math.Round(_stage.Percent) is double p && p < 1.0 ? "<1%" : Math.Round(_stage.Percent).ToString("0", CultureInfo.CurrentCulture) + "%");
		if (_save != null)
		{
			_save.Visibility = CanSave ? Visibility.Visible : Visibility.Collapsed;
			_save.Named(_stage.Sheet?.Jpeg == false ? "Save a copy of the turned picture (Ctrl S)" : "Save the turned picture (Ctrl S)");
		}
	}

	// The buttons at the sides come with the pointer, and go again when it rests.
	private void Over_(object sender, MouseEventArgs e)
	{
		Point p = e.GetPosition(_view);
		if (p == _lastMove)
		{
			return;
		}
		_lastMove = p;
		Near_(p);
	}

	private void Near_(Point p)
	{
		Thickness edge = _stage.Edge;
		double wide = _view!.ActualWidth, near = Math.Min(EdgeWide + 24.0, wide * 0.24);
		bool can = _all.Count > 1 && _crop == null && Mouse.LeftButton != MouseButtonState.Pressed && p.Y > edge.Top - 8.0 && p.Y < _view.ActualHeight - edge.Bottom;
		Sides();
		_back!.See(can && p.X < edge.Left + near);
		_on!.See(can && p.X > wide - edge.Right - near && p.X < wide - edge.Right + 12.0);
		if (_full.On)
		{
			_view.ClearValue(CursorProperty);
			_fullRise?.Go(true);
		}
		if (_full.On || _back.QaSeen || _on.QaSeen)
		{
			Hides();
		}
	}

	internal void QaPoint(Point p) => Near_(p);

	internal bool QaFlipsSeen => _back!.QaSeen || _on!.QaSeen;

	private Point _lastMove;

	internal void QaFlips()
	{
		Sides();
		_back!.QaSee();
		_on!.QaSee();
	}

	internal void QaUnseen()
	{
		_back!.QaSee(false);
		_on!.QaSee(false);
	}

	internal bool QaFootSeen => _foot is { IsVisible: true };

	internal int QaNow => _at;

	internal (Rect Back, Rect On) QaFlipsAt => (Of(_back!), Of(_on!));

	internal Rect Of(FrameworkElement e) => new Rect(e.TranslatePoint(default, (UIElement)Content), e.RenderSize);

	// ----- a file that cannot be shown

	private Border TroubleCard()
	{
		_troubleText = Text("", 14.0, L.Ink);
		(_troubleText.TextWrapping, _troubleText.TextTrimming, _troubleText.TextAlignment, _troubleText.MaxWidth, _troubleText.LineHeight) = (TextWrapping.Wrap, TextTrimming.None, TextAlignment.Center, 360.0, 20.0);
		double round = Kind switch { StyleKind.Mac => 26.0, StyleKind.Windows11 => 12.0, StyleKind.Windows7 => 6.0, _ => 0.0 };
		Border sign = new Border { Width = 96.0, Height = 96.0, CornerRadius = new CornerRadius(round), Background = L.SidePicked, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0.0, 0.0, 0.0, 20.0), Child = new TextBlock { Text = "\uEB9F", FontFamily = PcSettingsWindow.Glyphs, FontSize = 40.0, Foreground = L.Ink2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
		FilesButton other = Act(0xE7AC, "Open with another program", "Open with another program", OpenWith, () => _path.Length > 0);
		(other.HorizontalAlignment, other.Margin, other.On) = (HorizontalAlignment.Center, new Thickness(0.0, 20.0, 0.0, 0.0), true);
		StackPanel all = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		all.Children.Add(sign);
		all.Children.Add(_troubleText);
		all.Children.Add(other);
		return new Border { Child = all, Visibility = Visibility.Collapsed };
	}

	private void Trouble(string why)
	{
		_late?.Stop();
		_trouble = why;
		_stage.Clear();
		_ground?.Takes(null);
		Placed();
		if (_troubleCard != null)
		{
			_troubleText!.Text = why;
			_troubleCard.Visibility = Visibility.Visible;
			((_troubleCard.Child as StackPanel)!.Children[2]).Visibility = _path.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
			Percent();
			Marks();
			Facts();
		}
		if (_showWaits)
		{
			ShowNext();
		}
	}

	private void OpenWith()
	{
		if (_path.Length > 0)
		{
			FileShell.OpenWith(_path);
		}
	}

	// A word with something to take it back, which does not take the keyboard away.
	private void Note(string text, string word, Action act)
	{
		if (_noteCard == null)
		{
			return;
		}
		PhotosGlass g = _full.On ? _black : _glass;
		DockPanel d = new DockPanel();
		PhotosKey b = new PhotosKey(g, 0, word, word, delegate
		{
			NoNote();
			act();
		}, 28.0) { Margin = new Thickness(14.0, 0.0, 0.0, 0.0), On = true };
		DockPanel.SetDock(b, Dock.Right);
		d.Children.Add(b);
		d.Children.Add(Text(text, 13.0, g.Ink));
		(_noteCard.Background, _noteCard.BorderBrush, _noteCard.MaxWidth, _noteCard.Child) = (g.Body, g.Edge.Brush, 520.0, d);
		_noteRise!.Go(true);
		_noteOff ??= Later(7000.0, NoNote);
		_noteOff.Stop();
		_noteOff.Start();
	}

	private void NoNote() => _noteRise?.Go(false, () => _noteCard!.Child = null);

	internal void QaNote(string text) => Note(text, "Undo", delegate { });

	// ----- the strip and the details

	private FrameworkElement? _stripAt, _detailsAt;

	private Border? _stripUnder, _detailsUnder;

	private PhotosRise? _stripRise, _detailsRise;

	// What a pane at the edge is made of: nothing of a large picture may be seen through it.
	private Brush Docked => !L.Glass && Kind != StyleKind.Windows7 || L.Pal.HighContrast ? L.Bar : Kind == StyleKind.Windows7 ? L.Dark ? Solid(0x262E38) : Solid(0xDCE8F5) : _glass.Body;

	private void PutStrip()
	{
		_strip = new PhotosStrip(L, GoTo);
		_strip.Takes(_folder, _all.Select(s => (s.Name, s.Size, s.Changed)).ToList(), _at);
		if (Floats)
		{
			(_stripAt, _stripUnder) = Floating(_strip, new Thickness(2.0, 0.0, 2.0, 0.0));
			_strip.Round = Math.Max(0.0, _glass.Round - 1.0);
			_stripAt.HorizontalAlignment = HorizontalAlignment.Center;
		}
		else
		{
			(_stripAt, _stripUnder) = (new Border { Child = _strip, BorderBrush = L.Line, BorderThickness = new Thickness(0.0, 1.0, 0.0, 0.0), Background = Docked }, null);
			_strip.HorizontalAlignment = HorizontalAlignment.Center;
		}
		_stripAt.VerticalAlignment = VerticalAlignment.Bottom;
		_stripRise = new PhotosRise(_stripAt, 0.0, 20.0);
		Host.Children.Add(_stripAt);
	}

	internal void Strips()
	{
		_strips = !_strips;
		Keep("strip", _strips ? "1" : null);
		if (_strips)
		{
			TakeOut(ref _stripAt);
			_strip?.Close();
			PutStrip();
			if (_crop != null)
			{
				_stripAt!.Visibility = Visibility.Collapsed;   // (the bar for cutting stands there; it comes when that is over)
			}
			else
			{
				_stripRise!.Go(true);
			}
		}
		else if (_stripAt != null)
		{
			FrameworkElement at = _stripAt;
			PhotosStrip? strip = _strip;
			(_strip, _stripUnder) = (null, null);
			_stripRise!.Go(false, delegate
			{
				strip?.Close();
				Host.Children.Remove(at);
				_stripAt = ReferenceEquals(_stripAt, at) ? null : _stripAt;
			});
		}
		Lays();
		Marks();
	}

	private void TakeOut(ref FrameworkElement? pane)
	{
		if (pane != null)
		{
			Host.Children.Remove(pane);
			pane = null;
		}
	}

	private void PutDetails()
	{
		_detailRows = new StackPanel { Margin = new Thickness(16.0, 14.0, 16.0, 12.0) };
		ScrollViewer view = new ScrollViewer { Content = _detailRows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
		if (Floats)
		{
			(_detailsAt, _detailsUnder) = Floating(view, default);
			(_detailsAt.VerticalAlignment, _detailsAt.Margin) = (VerticalAlignment.Top, new Thickness(0.0, Mac ? 42.0 + Gap12 : Gap12, Gap12, Gap12));
		}
		else
		{
			(_detailsAt, _detailsUnder) = (new Border { Child = view, BorderBrush = L.Line, BorderThickness = new Thickness(1.0, 0.0, 0.0, 0.0), Background = Docked, Margin = new Thickness(0.0, 0.0, 0.0, Kind == StyleKind.Windows7 ? BarFoot : 0.0) }, null);
		}
		(_detailsAt.Width, _detailsAt.HorizontalAlignment) = (DetailsWide, HorizontalAlignment.Right);
		_detailsRise = new PhotosRise(_detailsAt, 24.0, 0.0);
		Host.Children.Add(_detailsAt);
		Facts();
	}

	internal void Details()
	{
		_details = !_details;
		Keep("details", _details ? "1" : null);
		if (_details)
		{
			TakeOut(ref _detailsAt);
			PutDetails();
			if (_crop != null)
			{
				_detailsAt!.Visibility = Visibility.Collapsed;
			}
			else
			{
				_detailsRise!.Go(true);
			}
		}
		else if (_detailsAt != null)
		{
			FrameworkElement at = _detailsAt;
			(_detailRows, _detailsUnder) = (null, null);
			_detailsRise!.Go(false, delegate
			{
				Host.Children.Remove(at);
				_detailsAt = ReferenceEquals(_detailsAt, at) ? null : _detailsAt;
			});
		}
		Lays();
		Marks();
	}

	private int _factsShown;

	private void Facts()
	{
		if (_detailRows == null)
		{
			return;
		}
		_facts.Cancel();
		CancellationToken stop = (_facts = new CancellationTokenSource()).Token;
		string path = _path;
		(int w, int h) = _stage.Sheet?.Path == path ? (_stage.Sheet.W, _stage.Sheet.H) : (0, 0);
		if (path.Length == 0)
		{
			_detailRows.Children.Clear();
			_factsShown = 0;
			return;
		}
		Task.Run(() => PhotosFacts.Read(path, w, h, stop), stop).ContinueWith(t => Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
		{
			if (!IsOver && !stop.IsCancellationRequested && _detailRows != null && t.IsCompletedSuccessfully)
			{
				Told(t.Result);
			}
		}));
	}

	// The name and the day at the top; what the camera did, what the file is and where it lies each on a card of its own.
	private void Told(List<(string Name, string Value)> facts)
	{
		string Of(string name) => facts.FirstOrDefault(f => f.Name == name).Value ?? "";
		_detailRows!.Children.Clear();
		_factsShown = facts.Count;
		TextBlock name = Line(Of("Name"), 15.0, L.Ink, strong: true, lines: 2);
		AutomationProperties.SetName(name, "Name: " + Of("Name"));
		_detailRows.Children.Add(name);
		bool taken = Of("Taken").Length > 0;
		TextBlock day = Line(taken ? Of("Taken") : "Changed " + Of("Changed"), 12.5, L.Ink2);
		day.Margin = new Thickness(0.0, 2.0, 0.0, 0.0);
		AutomationProperties.SetName(day, (taken ? "Taken: " : "") + day.Text);
		_detailRows.Children.Add(day);

		string camera = Of("Camera"), lens = Of("Lens");
		string[] light = (Of("Exposure") + ", " + Of("Focal length")).Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(static v => v.Split(" (")[0]).ToArray();
		if (camera.Length + lens.Length + light.Length > 0)
		{
			StackPanel p = new StackPanel();
			if (camera.Length > 0)
			{
				p.Children.Add(Line(camera, 13.0, L.Ink, strong: true));
			}
			if (lens.Length > 0)
			{
				p.Children.Add(Line(lens, 12.5, L.Ink2, lines: 2));
			}
			if (light.Length > 0)
			{
				System.Windows.Controls.Primitives.UniformGrid cells = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0.0, camera.Length + lens.Length > 0 ? 9.0 : 0.0, 0.0, 0.0) };
				foreach (string v in light)
				{
					TextBlock one = Line(v, 12.0, L.Ink);
					(one.TextAlignment, one.HorizontalAlignment) = (TextAlignment.Center, HorizontalAlignment.Center);
					cells.Children.Add(new Border { Child = one, BorderBrush = L.Line, BorderThickness = new Thickness(cells.Children.Count > 0 ? 1.0 : 0.0, 0.0, 0.0, 0.0) });
				}
				AutomationProperties.SetName(cells, "Exposure: " + string.Join(", ", light));
				p.Children.Add(cells);
			}
			Card(p);
		}
		Grid file = new Grid();
		file.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		file.ColumnDefinitions.Add(new ColumnDefinition());
		foreach ((string word, string value) in new[] { ("Pixels", Of("Dimensions")), ("Size", Of("Size")), ("Changed", taken ? Of("Changed") : "") })
		{
			if (value.Length > 0)
			{
				Pair(file, word, value);
			}
		}
		Card(file);
		Grid place = new Grid();
		place.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		place.ColumnDefinitions.Add(new ColumnDefinition());
		if (Of("Place").Length > 0)
		{
			Pair(place, "Place", Of("Place"));
		}
		string folder = Of("Folder");
		Pair(place, "Folder", Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } last ? last : folder, folder);
		Card(place);

		TextBlock Line(string text, double size, Brush ink, bool strong = false, int lines = 1)
		{
			TextBlock t = Text(text, size, ink, strong);
			Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
			t.LineHeight = Math.Round(size * 1.36);
			if (lines > 1)
			{
				(t.TextWrapping, t.MaxHeight) = (TextWrapping.Wrap, t.LineHeight * lines);
				t.ToolTip = text;
			}
			return t;
		}

		void Pair(Grid g, string word, string value, string? whole = null)
		{
			int row = g.RowDefinitions.Count;
			g.RowDefinitions.Add(new RowDefinition());
			TextBlock n = Line(word, 12.5, L.Ink2), v = Line(value, 12.5, L.Ink);
			double top = row > 0 ? 6.0 : 0.0;
			(n.Margin, v.Margin, v.TextAlignment) = (new Thickness(0.0, top, 10.0, 0.0), new Thickness(0.0, top, 0.0, 0.0), TextAlignment.Right);
			v.ToolTip = whole ?? value;
			AutomationProperties.SetName(v, word + ": " + (whole ?? value));
			Grid.SetRow(n, row);
			Grid.SetRow(v, row);
			Grid.SetColumn(v, 1);
			g.Children.Add(n);
			g.Children.Add(v);
		}

		void Card(UIElement inside) => _detailRows!.Children.Add(new Border { Child = inside, Background = L.Row, CornerRadius = new CornerRadius(Kind switch { StyleKind.Mac => 10.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 3.0, _ => 0.0 }), Padding = new Thickness(12.0, 10.0, 12.0, 10.0), Margin = new Thickness(-4.0, _detailRows.Children.Count == 2 ? 14.0 : 8.0, -4.0, 0.0) });
	}

	internal int QaFacts => _detailRows == null ? 0 : _factsShown;

	internal FrameworkElement? QaStripAt => _stripAt;

	internal FrameworkElement? QaDetailsAt => _detailsAt;

	internal FrameworkElement? QaCropBar => _cropBar;

	internal PhotosStrip? QaStrip => _strip;

	internal PhotosGround? QaGround => _ground;

	// ----- for the tests: where everything stands in the window

	internal Rect QaLies => _stage.Lies is Rect r && !r.IsEmpty ? new Rect(_stage.TranslatePoint(r.TopLeft, (UIElement)Content), r.Size) : r;

	// What the picture could have of the window if it kept no gap: below the bar, beside the details, above the strip.
	internal Rect QaFree
	{
		get
		{
			Thickness e = _stage.Edge;
			Point o = _stage.TranslatePoint(default, (UIElement)Content);
			return new Rect(o.X + e.Left - Gap12, o.Y + e.Top - Gap12, Math.Max(0.0, _stage.ActualWidth - e.Left - e.Right + 2.0 * Gap12), Math.Max(0.0, _stage.ActualHeight - e.Top - e.Bottom + 2.0 * Gap12));
		}
	}

	internal IEnumerable<(string Name, Rect At)> QaParts()
	{
		yield return ("the picture", QaLies);
		foreach (Panel bar in new Panel[] { Lead, Tools })
		{
			foreach (FrameworkElement e in bar.Children.OfType<FrameworkElement>().Where(static e => e.IsVisible && e.ActualWidth > 0.0))
			{
				yield return ("the bar's " + bar.Children.IndexOf(e), Of(e));
			}
		}
		if (_stripAt is { IsVisible: true })
		{
			yield return ("the strip", Of(_stripAt));
		}
		if (_detailsAt is { IsVisible: true })
		{
			yield return ("the details", Of(_detailsAt));
		}
		foreach (WindowButtons k in (Content as Grid)!.Children.OfType<WindowButtons>())
		{
			yield return ("the window's buttons", Of(k));
		}
	}

	internal double QaVeil => _veil?.Opacity ?? 0.0;

	// ----- the menu

	// What one sees now, also when it is turned and not saved.
	private void Use(bool wall)
	{
		if (_path.Length == 0)
		{
			return;
		}
		int page = _stage.Sheet?.Page ?? -1, quarters = QuartersOf(_path);
		void Told(string? wrong, string also, Action? back)
		{
			if (wrong != null && back == null)
			{
				Say(wrong);
			}
			else if (back != null)
			{
				Note(wrong ?? "This is your wallpaper now", wrong != null ? "Try again" : "Undo", back);
			}
			else
			{
				Say((wall ? "This is your wallpaper now" : "This is your lock screen now") + (also.Length > 0 ? ". " + also : ""), also.Length > 0 ? 6.0 : 2.4);
			}
		}
		if (wall)
		{
			PictureUse.Wallpaper(_path, page, quarters, Told);
		}
		else
		{
			PictureUse.LockScreen(_path, page, quarters, Told);
		}
	}

	private ContextMenu More()
	{
		bool has = _path.Length > 0, sheet = _stage.Sheet != null;
		List<object> rows = new List<object>();
		void Add(string word, int sign, Action act, bool can = true)
		{
			MenuItem m = TaskbarContextMenu.Leaf(word, sign, act);
			m.IsEnabled = can;
			rows.Add(m);
		}
		Add("Copy picture", 0xE8C8, CopyPicture, sheet);
		Add("Copy path", 0xE71B, CopyPath, has);
		Add("Show in folder", 0xE838, () => FileShell.OpenLocation(_path), has);
		Add("Open with\u2026", 0xE7AC, OpenWith, has);
		if (has && AskMenu.Files(new[] { _path }) is { } ask)
		{
			rows.Add(ask);
		}
		rows.Add(TaskbarContextMenu.Sep());
		Add("Set as wallpaper", 0xE91B, () => Use(wall: true), sheet);
		Add("Set as lock screen", 0xE72E, () => Use(wall: false), sheet);
		rows.Add(TaskbarContextMenu.Sep());
		if (_stage.Sheet?.Jpeg == true)
		{
			Add("Save", 0xE74E, Save, CanSave);
		}
		Add("Save a copy\u2026", 0xE792, () => SaveCopy(), sheet);
		Add("Crop and resize", 0xE7A8, Crop, sheet);
		Add("Turn to the left", 0xE7A7, () => Rotate(-1), sheet);
		Add("Turn to the right", 0xE7A6, () => Rotate(1), sheet);
		Add("Delete", 0xE74D, Delete, _at >= 0);
		rows.Add(TaskbarContextMenu.Sep());
		Add(_full.On ? "Leave full screen" : "Full screen", _full.On ? 0xE73F : 0xE740, Full, sheet);
		Add(_show != null ? "End slide show" : "Slide show", 0xE786, Show_, _all.Count > 1);
		if (!_full.On)
		{
			rows.Add(TaskbarContextMenu.Sep());
			rows.Add(TaskbarContextMenu.Check("Pictures of the folder", _strips, delegate { Strips(); }));
			rows.Add(TaskbarContextMenu.Check("Details", _details, delegate { Details(); }));
		}
		return Menu(rows.ToArray());
	}

	// ----- cutting out, straightening and another size

	private PhotosCrop? _crop;

	private Border? _cropBar;

	private PhotosRise? _cropRise;

	private double _cropHigh;

	private bool _cropWide;

	private PhotosChoice? _shapes;

	private PhotosScale? _scale;

	private TextBox? _cropW, _cropH;

	private bool _cropSets, _ownSize, _stands;

	private int _shape;

	private static readonly (string Name, double Shape)[] Shapes = { ("Free", 0.0), ("Original", -1.0), ("1:1", 1.0), ("4:3", 4.0 / 3.0), ("3:2", 1.5), ("16:9", 16.0 / 9.0) };

	private Size SeenSize
	{
		get
		{
			PhotosSheet s = _stage.Sheet!;
			(int w, int h) = QuartersOf(s.Path) % 2 != 0 ? (s.H, s.W) : (s.W, s.H);
			if (_stage.Lean != 0.0)
			{
				(w, h) = PhotosKeep.Left(w, h, _stage.Lean);
			}
			return new Size(w, h);
		}
	}

	internal void Crop()
	{
		if (_crop != null)
		{
			EndCrop();
			return;
		}
		if (_stage.Sheet == null || _full.On)
		{
			return;
		}
		(_shape, _stands, _ownSize) = (0, false, false);
		_crop = new PhotosCrop(L, () => _stage.Lies, () => SeenSize) { Twice = SaveCrop };
		_view!.Children.Insert(1, _crop);
		CropPanel();
		_back?.See(false);
		_on?.See(false);
		foreach (FrameworkElement? e in new[] { _stripAt, _detailsAt })
		{
			if (e != null)
			{
				e.Visibility = Visibility.Collapsed;
			}
		}
		Lays();
		_stage.Whole();
		_cropRise!.Go(true);
		_crop.Changed = delegate
		{
			if (!_ownSize)
			{
				Numbers();
			}
			else
			{
				Sized(_cropW!, _cropH!, across: true);
			}
		};
		Numbers();
		_crop.Focus();
		Marks();
	}

	private bool CropWide => (ActualWidth > 0.0 ? ActualWidth : Width) >= 760.0;

	// The fine scale above, below it the shapes, the size and what to do with it; in a small window on two lines.
	private void CropPanel()
	{
		string was = _cropW?.Text ?? "", high = _cropH?.Text ?? "";
		if (_cropBar != null)
		{
			_view!.Children.Remove(_cropBar);
		}
		_cropWide = CropWide;
		_scale = new PhotosScale(_glass) { Value = _stage.Lean, Changed = Leans, Held = on => _crop?.Lines(on) };
		_shapes = new PhotosChoice(_glass, "Shape", Shapes.Select((s, i) => Name_(i)).ToArray(), _shape, Shaped) { Hint = static (i, c) => c.ToolTip = i > 2 ? Shapes[i].Name + "\nAgain: the other way round" : Shapes[i].Name };
		(Grid wide, TextBox w) = Field("Width", 68.0, lens: false);
		(Grid tall, TextBox h) = Field("Height", 68.0, lens: false);
		(_cropW, _cropH) = (w, h);
		_cropSets = true;
		(w.Text, h.Text) = (was, high);
		_cropSets = false;
		w.TextChanged += delegate { Sized(w, h, across: true); };
		h.TextChanged += delegate { Sized(h, w, across: false); };
		TextBlock by = Text("\u00d7", 13.0, _glass.Ink2), px = Text("px", 12.5, _glass.Ink2);
		(by.Margin, px.Margin) = (new Thickness(6.0, 0.0, 6.0, 1.0), new Thickness(6.0, 0.0, 0.0, 1.0));
		PhotosKey save = new PhotosKey(_glass, 0, "Save a copy", "Save a copy (Enter)", SaveCrop, 30.0) { Fill = L.Accent, FillInk = OnAccent }, no = new PhotosKey(_glass, 0, "Cancel", "Cancel (Esc)", EndCrop, 30.0);
		StackPanel size = Row(wide, by, tall, px);
		StackPanel rows = new StackPanel();
		_scale.HorizontalAlignment = HorizontalAlignment.Center;
		rows.Children.Add(_scale);
		if (_cropWide)
		{
			(size.Margin, no.Margin, save.Margin) = (new Thickness(18.0, 0.0, 14.0, 0.0), new Thickness(0.0, 0.0, 4.0, 0.0), default);
			StackPanel one = Row(_shapes, size, no, save);
			one.Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
			rows.Children.Add(one);
		}
		else
		{
			_shapes.HorizontalAlignment = HorizontalAlignment.Center;
			_shapes.Margin = new Thickness(0.0, 6.0, 0.0, 8.0);
			rows.Children.Add(_shapes);
			DockPanel two = new DockPanel { LastChildFill = false };
			DockPanel.SetDock(save, Dock.Right);
			two.Children.Add(no);
			two.Children.Add(save);
			size.Margin = new Thickness(12.0, 0.0, 12.0, 0.0);
			two.Children.Add(size);
			rows.Children.Add(two);
		}
		_cropBar = _glass.Pane(rows, new Thickness(12.0, 10.0, 12.0, 12.0), 22.0);
		(_cropBar.VerticalAlignment, _cropBar.HorizontalAlignment, _cropBar.Margin) = (VerticalAlignment.Bottom, HorizontalAlignment.Center, new Thickness(0.0, 0.0, 0.0, Gap12));
		_cropBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		_cropHigh = Math.Ceiling(_cropBar.DesiredSize.Height) - Gap12;
		_cropRise = new PhotosRise(_cropBar, 0.0, 24.0);
		_view!.Children.Add(_cropBar);
	}

	// White or nearly black, whichever is easier to read on the colour of the user.
	private Brush OnAccent => L.Accent is SolidColorBrush { Color: var c } && 0.3 * c.R + 0.59 * c.G + 0.11 * c.B > 150.0 ? Solid(0x1E1C1A) : Brushes.White;

	private string Name_(int i) => _stands && i > 2 ? string.Join(":", Shapes[i].Name.Split(':').Reverse()) : Shapes[i].Name;

	private void Shaped(int i)
	{
		if (_crop == null || _shapes == null)
		{
			return;
		}
		if (i == _shape && i > 2)
		{
			_stands = !_stands;
			for (int k = 3; k < Shapes.Length; k++)
			{
				_shapes.Word(k, Name_(k));
			}
		}
		(_shape, _shapes.Now, _ownSize) = (i, i, false);
		double shape = Shapes[i].Shape;
		_crop.Shapes(shape < 0.0 ? SeenSize.Width / SeenSize.Height : _stands && i > 2 ? 1.0 / shape : shape);
		if (shape != 0.0)
		{
			_crop.Widest();
		}
	}

	internal void QaShape(int i) => Shaped(i);

	internal void QaLean(double degrees) => _scale!.Value = degrees;

	private void Leans(double degrees)
	{
		if (_crop == null)
		{
			return;
		}
		_stage.Lean = degrees;
		_crop.InvalidateVisual();
		_crop.Changed?.Invoke();
	}

	// The size the piece has, until the user wants another.
	private void Numbers()
	{
		Int32Rect p = _crop!.Pixels;
		_cropSets = true;
		(_cropW!.Text, _cropH!.Text) = (p.Width.ToString(CultureInfo.InvariantCulture), p.Height.ToString(CultureInfo.InvariantCulture));
		_cropSets = false;
	}

	private void Sized(TextBox typed, TextBox other, bool across)
	{
		if (_cropSets || _crop == null)
		{
			return;
		}
		Int32Rect p = _crop.Pixels;
		_ownSize = true;
		if (int.TryParse(typed.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0)
		{
			_cropSets = true;
			other.Text = Math.Max(1, (int)Math.Round(across ? (double)n * p.Height / p.Width : (double)n * p.Width / p.Height)).ToString(CultureInfo.InvariantCulture);
			_cropSets = false;
		}
	}

	internal (Int32Rect? Part, int W, int H)? Cut()
	{
		if (_crop == null || !int.TryParse(_cropW!.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int w) || !int.TryParse(_cropH!.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int h) || w < 1 || h < 1 || w > 30000 || h > 30000 || (long)w * h > 200_000_000L)
		{
			return null;
		}
		Int32Rect p = _crop.Pixels;
		Size all = SeenSize;
		if (_stage.Lean != 0.0)
		{
			return (p, w == p.Width && h == p.Height ? 0 : w, w == p.Width && h == p.Height ? 0 : h);   // (of what is left of the straightened one)
		}
		bool whole = p.X == 0 && p.Y == 0 && p.Width == (int)all.Width && p.Height == (int)all.Height;
		int quarters = QuartersOf(_path);
		Int32Rect lies = PhotosWic.Lies(p, (int)all.Width, (int)all.Height, PhotosKeep.Turned(1, quarters));
		return (whole ? null : lies, w == p.Width && h == p.Height ? 0 : w, w == p.Width && h == p.Height ? 0 : h);
	}

	private void SaveCrop()
	{
		if (_crop == null)
		{
			return;
		}
		if (Cut() is not { } c)
		{
			Say("Give a width and a height of 1 to 30000 pixels.");
			return;
		}
		SaveCopy(c.Part, c.W, c.H);
	}

	internal PhotosCrop? QaCrop => _crop;

	internal (string, string) QaCropSize
	{
		get => (_cropW!.Text, _cropH!.Text);
		set => _cropW!.Text = value.Item1;
	}

	private void EndCrop()
	{
		if (_crop == null)
		{
			return;
		}
		_view?.Children.Remove(_crop);
		if (_cropBar is { } bar && _view is { } view)
		{
			bar.IsHitTestVisible = false;
			_cropRise!.Go(false, () => view.Children.Remove(bar));
		}
		(_crop, _cropBar, _cropW, _cropH, _scale, _shapes, _cropRise) = (null, null, null, null, null, null, null);
		_stage.Lean = 0.0;
		foreach (FrameworkElement? e in new[] { _stripAt, _detailsAt })
		{
			if (e != null)
			{
				e.Visibility = Visibility.Visible;
			}
		}
		Lays();
		_stage.Whole();
		_stage.Focus();
		Marks();
	}
}
