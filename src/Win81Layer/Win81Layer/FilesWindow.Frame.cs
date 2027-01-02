#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace Win81Layer;

// The four frames around the same list.
internal sealed partial class FilesWindow
{
	private double _sideWidth, _detailsWidth;

	private bool _sideOn, _detailsOn;

	private Border _askBox = null!;

	private FrameworkElement _sideHolder = null!, _detailsHolder = null!;

	private RowDefinition? _detailsRow;

	private WindowButtons _keys = null!;

	private UIElement Build()
	{
		_sideWidth = double.TryParse(FilesKept.Get("side width"), out double sw) ? Math.Clamp(sw, 120.0, 460.0) : Kind == StyleKind.Mac ? 196.0 : 214.0;
		_detailsWidth = double.TryParse(FilesKept.Get("details width"), out double dw) ? Math.Clamp(dw, 180.0, 560.0) : 260.0;
		_sideOn = FilesKept.Get("side on") != "0";
		_detailsOn = FilesKept.Get("details") is string d ? d == "1" : Kind == StyleKind.Windows7;

		_side = new FileSide(_look, _pictures)
		{
			Opened = (place, beside) =>
			{
				if (beside)
				{
					NewTab(place, front: false);
				}
				else
				{
					Go(place);
				}
			},
			Menu = SideMenu,
			Dropped = Drop,
			Changed = delegate
			{
				foreach (FilesWindow w in Open_)
				{
					w._side.Fill();
				}
			}
		};
		_way = new FileWay(_look, _pictures, field: !_look.Mac)
		{
			Opened = (place, beside) =>
			{
				if (beside)
				{
					NewTab(place);
				}
				else
				{
					Go(place);
				}
			},
			Typed = GoTyped,
			Inside = InsideMenu,
			Dropped = Drop,
			Left = delegate { _front.TakeKeys(); },
			Copied = CopyThis,
			Menu = WayMenu
		};
		_strip = new FileTabs(_look)
		{
			Chosen = i => ToTab(_tabs[i]),
			Closed = CloseTab,
			Added = delegate { NewTab(_tab.Place); },
			Moved = (from, to) =>
			{
				Tab t = _tabs[from];
				_tabs.RemoveAt(from);
				_tabs.Insert(to, t);
				Titles();
			},
			Menu = TabMenu,
			Torn = TornOut,
			Dropped = Drop
		};
		_zoom = new FileZoom(_look) { Chosen = px => ViewAs(FileView.Icons, px), Visibility = Visibility.Hidden, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0.0, 0.0, 8.0, 0.0) };
		_details = new FileDetails(_look, _pictures, flat: Kind == StyleKind.Windows7);
		_title = Text("", 15.0, _look.Ink, strong: true);
		_count = Text("", 12.0, _look.Ink2);
		_host = new Grid { ClipToBounds = true };
		_host.Children.Add(_list);
		_keys = new WindowButtons(this, canMinimize: !Choosing, canEnlarge: !Choosing);
		_keys.Dress(Kind, _look.Dark, _look.Ink);
		_askBox = new Border { Visibility = Visibility.Collapsed, Background = _look.Pal.Card, BorderBrush = _look.Pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(_look.Mac ? 10.0 : _look.Kind == StyleKind.Windows11 ? 7.0 : 0.0), Padding = new Thickness(16.0, 12.0, 12.0, 12.0), Margin = new Thickness(18.0), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 560.0 };

		Grid all = Kind switch { StyleKind.Mac => Mac(), StyleKind.Windows11 => Eleven(), StyleKind.Windows81 => EightOne(), _ => Seven() };
		if (Choosing && Kind != StyleKind.Mac)
		{
			all.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			all.Children.Add(At(PickRow(), all.RowDefinitions.Count - 1));
		}
		Sides();
		return all;
	}

	private TextBlock Text(string s, double size, Brush ink, bool strong = false) => new TextBlock { Text = s, FontFamily = _look.Face.FontFamily, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, FontSize = size, Foreground = ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

	private FilesButton Act(int sign, string word, string name, Action act, Func<bool>? can = null, Func<bool>? on = null, double space = 1.0)
	{
		FilesButton b = new FilesButton(_look, sign, word, name, act) { Margin = new Thickness(space, 0.0, space, 0.0), VerticalAlignment = VerticalAlignment.Center };
		if (can != null)
		{
			_ables.Add((b, can));
		}
		if (on != null)
		{
			_marks.Add((b, on));
		}
		if (act == Back || act == Ahead)
		{
			bool back = act == Back;
			b.Named(name + "\nThe right button shows where to");
			b.MouseRightButtonUp += delegate(object _, MouseButtonEventArgs e)
			{
				e.Handled = true;
				Below(WayBack(back), b);
			};
		}
		return b;
	}

	private FilesButton ActMenu(int sign, string word, string name, Func<ContextMenu> menu, Func<bool>? can = null)
	{
		FilesButton b = null!;
		b = new FilesButton(_look, sign, word, name, delegate { Below(menu(), b); }, menu: true) { Margin = new Thickness(1.0, 0.0, 1.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
		if (can != null)
		{
			_ables.Add((b, can));
		}
		return b;
	}

	// A menu hangs from its button; a second click on the button closes it.
	private ContextMenu? _hanging;

	private long _hung;

	private UIElement? _hungFrom;

	private void Below(ContextMenu m, UIElement under)
	{
		if (ReferenceEquals(_hungFrom, under) && Environment.TickCount64 - _hung < 250L)
		{
			_hungFrom = null;
			return;
		}
		m.PlacementTarget = under;
		m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
		m.VerticalOffset = 2.0;
		m.Closed += delegate { (_hung, _hungFrom, _hanging) = (Environment.TickCount64, under, null); };
		_hanging = m;
		MenuMotion.SetFrom(m, under as FilesButton);   // (the new design: it grows out of its button)
		m.IsOpen = true;
	}

	internal void QaBelow(ContextMenu m, UIElement under) => Below(m, under);

	private Rectangle1 Space() => new Rectangle1(_look.Line);

	// A thin line between two groups of buttons.
	private sealed class Rectangle1 : FrameworkElement
	{
		private readonly Brush _b;

		internal Rectangle1(Brush b)
		{
			_b = b;
			(Width, Margin) = (1.0, new Thickness(6.0, 8.0, 6.0, 8.0));
		}

		protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(_b, null, new Rect(0.0, 0.0, 1.0, ActualHeight));
	}

	private Grid SearchBox(double width, double height)
	{
		Grid field = new Grid { Width = width, Height = height, VerticalAlignment = VerticalAlignment.Center };
		field.Children.Add(new Border { Background = _look.Field, BorderBrush = _look.FieldEdge, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(Kind switch { StyleKind.Mac => height / 2.0, StyleKind.Windows11 => 5.0, StyleKind.Windows7 => 2.0, _ => 0.0 }), SnapsToDevicePixels = true });
		bool right = Kind is StyleKind.Windows81 or StyleKind.Windows7 or StyleKind.Windows11;
		TextBlock lens = new TextBlock { Text = "\uE721", FontFamily = PcSettingsWindow.Glyphs, FontSize = 12.5, Foreground = _look.Ink2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left, Padding = new Thickness(right ? 6.0 : 11.0, 4.0, right ? 9.0 : 6.0, 4.0), Background = Brushes.Transparent, Cursor = Cursors.Arrow, ToolTip = "Kind, size and date" };
		AutomationProperties.SetName(lens, "Narrow the search");
		lens.MouseLeftButtonDown += delegate(object _, MouseButtonEventArgs e)
		{
			e.Handled = true;
			Below(SearchMenu(), lens);
		};
		Thickness room = right ? new Thickness(9.0, 0.0, 28.0, 1.0) : new Thickness(31.0, 0.0, 12.0, 1.0);
		_cue = Text("Search", 13.0, _look.Ink2);
		_cue.Margin = new Thickness(room.Left + 2.0, 0.0, room.Right, 1.0);
		_cue.IsHitTestVisible = false;
		_search = new TextBox { Background = Brushes.Transparent, BorderThickness = default, Foreground = _look.Ink, CaretBrush = _look.Ink, SelectionBrush = _look.Accent, MinHeight = 0.0, Margin = room, VerticalContentAlignment = VerticalAlignment.Center, FontFamily = _look.Face.FontFamily, FontSize = 13.0, Template = PcSettingsWindow.PlainTextBoxTemplate(), FocusVisualStyle = null };
		_search.TextChanged += delegate { Searched(); };
		_search.PreviewKeyDown += delegate(object _, KeyEventArgs e)
		{
			if (e.Key is Key.Down or Key.Enter)
			{
				e.Handled = true;
				if (_front.PickedCount == 0)
				{
					_front.Move(1);
				}
				_front.TakeKeys();
			}
			else if (e.Key == Key.Escape)
			{
				e.Handled = true;
				_search.Text = "";
				_front.TakeKeys();
			}
		};
		field.Children.Add(_search);
		field.Children.Add(lens);
		field.Children.Add(_cue);
		WindowChrome.SetIsHitTestVisibleInChrome(field, true);
		return field;
	}

	private static T At<T>(T e, int row, int column = 0, int columns = 1, int rows = 1) where T : UIElement
	{
		Grid.SetRow(e, row);
		Grid.SetColumn(e, column);
		if (columns > 1)
		{
			Grid.SetColumnSpan(e, columns);
		}
		if (rows > 1)
		{
			Grid.SetRowSpan(e, rows);
		}
		return e;
	}

	private static Grid Rows(params double[] heights)   // NaN: what is left; below nought: as much as it needs
	{
		Grid g = new Grid();
		foreach (double h in heights)
		{
			g.RowDefinitions.Add(new RowDefinition { Height = double.IsNaN(h) ? new GridLength(1.0, GridUnitType.Star) : h < 0.0 ? GridLength.Auto : new GridLength(h) });
		}
		return g;
	}

	private static Grid Columns(params double[] widths)
	{
		Grid g = new Grid();
		foreach (double w in widths)
		{
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = double.IsNaN(w) ? new GridLength(1.0, GridUnitType.Star) : w < 0.0 ? GridLength.Auto : new GridLength(w) });
		}
		return g;
	}

	// The side, the files, the details, with edges that can be dragged.
	private Grid Middle(bool sideToo)
	{
		Grid g = Columns(0.0, double.NaN, 0.0);
		_detailsColumn = g.ColumnDefinitions[2];
		if (sideToo)
		{
			_sideColumn = g.ColumnDefinitions[0];
			Grid side = new Grid();
			side.Children.Add(_side);
			side.Children.Add(new Border { BorderBrush = _look.Line, BorderThickness = new Thickness(0.0, 0.0, 1.0, 0.0), IsHitTestVisible = false });
			side.Children.Add(Edge(true));
			_sideHolder = side;
			g.Children.Add(side);
		}
		g.Children.Add(At(_host, 0, 1));
		if (Kind != StyleKind.Windows7)
		{
			Grid details = new Grid { Visibility = Visibility.Collapsed };
			if (Kind == StyleKind.Mac)
			{
				details.Children.Add(Pane(_details, new Thickness(2.0, 2.0, 8.0, 2.0)));
			}
			else
			{
				details.Children.Add(_details);
				details.Children.Add(new Border { BorderBrush = _look.Line, BorderThickness = new Thickness(1.0, 0.0, 0.0, 0.0), IsHitTestVisible = false });
			}
			details.Children.Add(Edge(false));
			_detailsHolder = details;
			g.Children.Add(At(details, 0, 2));
		}
		return g;
	}

	private FrameworkElement Edge(bool side) => new Grip(this, Brushes.Transparent, side ? _look.Mac ? _look.Lifted : _look.Ink2 : _look.Ink2)
	{
		HorizontalAlignment = side ? HorizontalAlignment.Right : HorizontalAlignment.Left,
		Turned = !side,
		Now = () => side ? _sideWidth : _detailsWidth,
		To = (w, _) =>
		{
			if (side)
			{
				_sideWidth = Math.Clamp(w, 120.0, Math.Min(460.0, ActualWidth - 260.0));
			}
			else
			{
				_detailsWidth = Math.Clamp(w, 180.0, Math.Min(560.0, ActualWidth - 300.0));
			}
			Sides();
		},
		Kept = () => FilesKept.Set(side ? "side width" : "details width", (side ? _sideWidth : _detailsWidth).ToString("0")),
		Twice = delegate
		{
			(_sideWidth, _detailsWidth) = side ? (Kind == StyleKind.Mac ? 196.0 : 214.0, _detailsWidth) : (_sideWidth, 260.0);
			Sides(true);
			FilesKept.Set(side ? "side width" : "details width", null);
		}
	};

	// An edge that can be dragged. Under the pointer it shows as a line; two clicks put it back to what fits.
	internal sealed class Grip : FrameworkElement
	{
		private readonly UIElement _frame;

		private readonly Brush _rest, _held;

		private double _from, _was;

		private bool _moved;

		internal Func<double> Now = () => 0.0;

		internal Action<double, bool> To = delegate { };   // the width, and whether Shift is held: all of them

		internal Action? Kept, Twice;

		internal bool Turned;   // wider to the left

		internal double Line = -1.0;   // where the line is that it moves; below nought: in the middle

		internal Grip(UIElement frame, Brush rest, Brush held)
		{
			(_frame, _rest, _held) = (frame, rest, held);
			(Width, Cursor) = (8.0, Cursors.SizeWE);
			WindowChrome.SetIsHitTestVisibleInChrome(this, true);
		}

		protected override void OnRender(DrawingContext dc)
		{
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
			double x = Line >= 0.0 ? Line : Math.Floor(ActualWidth / 2.0);
			if (_rest != Brushes.Transparent)
			{
				dc.DrawRectangle(_rest, null, new Rect(x, 0.0, 1.0, ActualHeight));
			}
			if (IsMouseOver || IsMouseCaptured)
			{
				dc.PushOpacity(IsMouseCaptured ? 0.9 : 0.5);
				dc.DrawRoundedRectangle(_held, null, new Rect(x - 1.0, 4.0, 3.0, Math.Max(0.0, ActualHeight - 8.0)), 1.5, 1.5);
				dc.Pop();
			}
		}

		protected override void OnMouseEnter(MouseEventArgs e)
		{
			base.OnMouseEnter(e);
			InvalidateVisual();
		}

		protected override void OnMouseLeave(MouseEventArgs e)
		{
			base.OnMouseLeave(e);
			InvalidateVisual();
		}

		protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
		{
			base.OnMouseLeftButtonDown(e);
			e.Handled = true;
			if (e.ClickCount == 2)
			{
				Twice?.Invoke();
				return;
			}
			(_from, _was, _moved) = (e.GetPosition(_frame).X, Now(), false);
			CaptureMouse();
			InvalidateVisual();
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			if (IsMouseCaptured)
			{
				double by = e.GetPosition(_frame).X - _from;
				if (_moved || Math.Abs(by) >= 2.0)
				{
					_moved = true;
					To(Math.Round(Turned ? _was - by : _was + by), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
				}
			}
		}

		protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
		{
			base.OnMouseLeftButtonUp(e);
			if (IsMouseCaptured)
			{
				ReleaseMouseCapture();
				if (_moved)
				{
					Kept?.Invoke();
				}
			}
			InvalidateVisual();
		}
	}

	// A pane of glass that lies on the window, with the light on its upper edge.
	private Border Pane(UIElement inside, Thickness margin, Brush? body = null)
	{
		Border pane = new Border { Margin = margin, CornerRadius = new CornerRadius(PaneRound), Background = body ?? _look.Glassy, BorderBrush = _look.Rim, BorderThickness = new Thickness(1.0), Child = inside };
		return pane;
	}

	private const double PaneRound = 12.0, PaneEdge = 8.0;

	// Buttons that belong together, in one capsule of glass.
	private Border Capsule(params UIElement[] parts) => new Border { Height = 32.0, CornerRadius = new CornerRadius(16.0), Background = _look.Glassy, BorderBrush = _look.Rim, BorderThickness = new Thickness(1.0), Padding = new Thickness(1.0), VerticalAlignment = VerticalAlignment.Center, Child = Row(parts) };

	// The window's own colour everywhere but under the side, which has its own piece of glass.
	internal sealed class Ground : FrameworkElement
	{
		private readonly Brush _body;

		private readonly Func<double> _side;

		private readonly Brush? _light;

		private readonly Pen? _rim;

		internal Ground(Brush body, Func<double> side, Brush? light, Pen? rim)
		{
			(_body, _side, _light, _rim) = (body, side, light, rim);
			IsHitTestVisible = false;
			foreach (DrawingVisual v in _pieces)
			{
				AddVisualChild(v);
			}
		}

		// In pieces, and the largest one a plain rectangle: whatever moves on it (the files) draws it again with every picture, and
		// the drawing leaves out the pieces it does not touch.
		private readonly DrawingVisual[] _pieces = { new DrawingVisual(), new DrawingVisual(), new DrawingVisual(), new DrawingVisual(), new DrawingVisual(), new DrawingVisual(), new DrawingVisual() };

		protected override int VisualChildrenCount => _pieces.Length;

		protected override Visual GetVisualChild(int i) => _pieces[i];

		protected override void OnRender(DrawingContext dc)
		{
			Rect all = new Rect(RenderSize);
			double w = Math.Ceiling(_side());
			bool pane = w >= 30.0 && all.Height >= 40.0;
			Draw(0, d => d.DrawRectangle(_body, null, pane ? new Rect(w, 0.0, Math.Max(0.0, all.Width - w), all.Height) : all));
			Draw(1, d =>
			{
				if (pane)
				{
					CombinedGeometry g = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0.0, 0.0, w, all.Height)), new RectangleGeometry(new Rect(PaneEdge + 0.5, PaneEdge + 0.5, Math.Max(0.0, w - PaneEdge - 1.0), all.Height - 2.0 * PaneEdge - 1.0), PaneRound, PaneRound));
					g.Freeze();
					d.DrawGeometry(_body, null, g);
				}
			});
			// light from above on the bar, and along the upper edge of the sheet
			Draw(2, d =>
			{
				if (_light != null)
				{
					d.DrawRectangle(_light, null, new Rect(0.0, 0.0, all.Width, Math.Min(all.Height, LightTall)));
				}
			});
			bool rim = _rim != null && all.Width > 40.0 && all.Height > 40.0 && Window.GetWindow(this)?.WindowState != WindowState.Maximized;
			const double c = 9.0;
			Rim(3, new Rect(0.0, 0.0, all.Width, c));
			Rim(4, new Rect(0.0, Math.Max(0.0, all.Height - c), all.Width, c));
			Rim(5, new Rect(0.0, c, 1.0, Math.Max(0.0, all.Height - 2.0 * c)));
			Rim(6, new Rect(Math.Max(0.0, all.Width - 1.0), c, 1.0, Math.Max(0.0, all.Height - 2.0 * c)));

			void Rim(int i, Rect part) => Draw(i, d =>
			{
				if (!rim)
				{
					return;
				}
				d.PushClip(new RectangleGeometry(part));
				d.DrawRoundedRectangle(null, _rim, new Rect(0.5, 0.5, all.Width - 1.0, all.Height - 1.0), 7.5, 7.5);
				d.Pop();
			});

			void Draw(int i, Action<DrawingContext> how)
			{
				using DrawingContext d = _pieces[i].RenderOpen();
				how(d);
			}
		}
	}

	private Ground? _ground;

	private const double LightTall = 92.0;   // (where the files begin)

	private readonly Spring _sideNow = new Spring(0.0, 0.26, 1.0, 0.5), _detailsNow = new Spring(0.0, 0.26, 1.0, 0.5);

	private bool SidesMove(double dt)
	{
		bool more = _sideNow.Step(dt) | _detailsNow.Step(dt);
		if (_over)
		{
			return false;
		}
		Widths(more);
		return more;
	}

	private void Widths(bool moving)
	{
		double side = Math.Max(0.0, _sideNow.Value), details = Math.Max(0.0, _detailsNow.Value);
		_sideColumn.Width = new GridLength(side);
		_sideHolder.Visibility = side > 1.0 ? Visibility.Visible : Visibility.Collapsed;
		if (_detailsRow != null)
		{
			_detailsRow.Height = new GridLength(details);
		}
		else
		{
			_detailsColumn.Width = new GridLength(details);
		}
		_detailsHolder.Visibility = details > 1.0 ? Visibility.Visible : Visibility.Collapsed;
		_ground?.InvalidateVisual();
	}

	private void Sides(bool gently = false)
	{
		double w = ActualWidth > 0.0 ? ActualWidth : Width;
		bool side = _sideOn && w >= 560.0, details = _detailsOn && (Kind == StyleKind.Windows7 || w >= (side ? _sideWidth : 0.0) + _detailsWidth + 260.0);
		(double sideTo, double detailsTo) = (side ? _sideWidth + (Kind == StyleKind.Mac ? PaneEdge : 0.0) : 0.0, details ? _detailsRow != null ? 64.0 : _detailsWidth : 0.0);
		if (gently && Motion.Enabled && IsLoaded)
		{
			_sideNow.Go(sideTo, MacSprings.Of27.Move);
			_detailsNow.Go(detailsTo, MacSprings.Of27.Move);
			Frames.Run(SidesMove);
		}
		else if (_sideNow.Target != sideTo || _detailsNow.Target != detailsTo || _sideNow.Resting && _detailsNow.Resting)   // (a window that only changes its size does not stop the movement)
		{
			_sideNow.Jump(sideTo);
			_detailsNow.Jump(detailsTo);
			Widths(false);
		}
		if (Kind == StyleKind.Mac && _macRoom != null)
		{
			// without the side the three lights stand on the bar itself
			_macRoom.Width = new GridLength(side || !_keys.AtLeft ? 0.0 : WindowButtons.MacRoom + 16.0);
		}
	}

	private ColumnDefinition? _macRoom;

	private Grid? _macSearch;   // narrower in a narrow window

	private readonly List<FrameworkElement> _firstToGo = new List<FrameworkElement>();   // buttons a narrow window can do without

	private void Narrow()
	{
		Sides();
		double lights = Kind == StyleKind.Mac && !_keys.AtLeft ? WindowButtons.MacRoom + 4.0 : 0.0;   // (what they take of the bar)
		if (_macSearch != null)
		{
			_macSearch.Width = Math.Clamp(ActualWidth - _sideNow.Target - 360.0 - lights - (Choosing ? 130.0 : 0.0), 110.0, 190.0);
		}
		foreach (FrameworkElement e in _firstToGo)
		{
			e.Visibility = ActualWidth < (double)e.Tag + lights ? Visibility.Collapsed : Visibility.Visible;
		}
	}

	private T Spare<T>(T e, double below) where T : FrameworkElement
	{
		e.Tag = below;
		_firstToGo.Add(e);
		return e;
	}

	internal (Action Switch, Func<double> Wide, Func<double> Mark) QaFrame => (SideSwitch, () => _sideNow.Value, () => _strip.QaMark);

	private void SideSwitch()
	{
		_sideOn = !_sideOn;
		FilesKept.Set("side on", _sideOn ? "1" : "0");
		Sides(true);
		Marks();
	}

	private void DetailsSwitch()
	{
		_detailsOn = !_detailsOn;
		FilesKept.Set("details", _detailsOn ? "1" : "0");
		Sides(true);
		Status();
		Marks();
	}

	private bool Real => !FilePlace.IsMade(_tab.Place) && !Finding;

	private bool Any => _front.PickedCount > 0 && _front.Picked.All(e => !e.Drive && e.Was == null);


	private StackPanel Row(params UIElement?[] parts)
	{
		StackPanel p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
		foreach (UIElement? e in parts)
		{
			if (e != null)
			{
				p.Children.Add(e);
			}
		}
		return p;
	}

	// The row of tabs has a plus of its own; one in the bar only where that row comes with the second tab.
	private UIElement? PlusInBar() => FilesKept.Get("tabs") != "0" ? null : Act(0xE710, "", "New tab (Ctrl+T)", () => NewTab(_tab.Place));

	private bool CanBack => _tab.Back.Count > 0 || Finding;

	// ----- a Mac's: one sheet of glass, and on it the side as a pane of its own, the buttons in capsules, the tabs in one long one

	private Grid Mac()
	{
		Grid all = Columns(0.0, double.NaN);
		_sideColumn = all.ColumnDefinitions[0];
		bool left = _keys.AtLeft;
		_ground = new Ground(_look.Page, () => _sideNow.Value, _look.Glass ? WindowGlass.Light(_look.Dark, LightTall) : null, _look.Glass ? new Pen(_look.Rim, 1.0) : null);
		all.Children.Add(At(_ground, 0, 0, 2));
		Grid side = new Grid { ClipToBounds = true };
		Grid inside = Rows(left ? 42.0 : 8.0, double.NaN, 6.0);   // (with the lights at the right the side begins at the top)
		WindowChrome.SetIsHitTestVisibleInChrome(_side, !left);
		inside.Children.Add(At(_side, 1));
		side.Children.Add(Pane(inside, new Thickness(PaneEdge, PaneEdge, 0.0, PaneEdge), _look.Side));
		side.Children.Add(Edge(true));
		_sideHolder = side;
		all.Children.Add(side);

		Grid right = Rows(56.0, 0.0, double.NaN, 34.0);
		_tabRow = right.RowDefinitions[1];
		Grid bar = Columns(0.0, -1.0, double.NaN, -1.0, -1.0);
		_macRoom = bar.ColumnDefinitions[0];
		bar.Margin = new Thickness(12.0, 4.0, left ? 12.0 : WindowButtons.MacRoom + 22.0, 0.0);
		bar.Children.Add(At(Capsule(Act(0xE76B, "", "Back (Alt+Left)", Back, () => CanBack, space: 0.0), Act(0xE76C, "", "Forward (Alt+Right)", Ahead, () => _tab.Ahead.Count > 0, space: 0.0)), 0, 1));
		_title.Margin = new Thickness(14.0, 0.0, 12.0, 1.0);
		_title.IsHitTestVisible = false;
		bar.Children.Add(At<UIElement>(Choosing ? TwoLines() : _title, 0, 2));
		// the three views, as one control
		Border views = Spare(Capsule(
			Act(0xF0E2, "", "As icons (Ctrl+1)", () => ViewAs(FileView.Icons), on: () => _manner.View == FileView.Icons, space: 0.0),
			Act(0xE8FD, "", "As a list (Ctrl+2)", () => ViewAs(FileView.Details), on: () => _manner.View == FileView.Details, space: 0.0),
			Act(0xE89A, "", "As columns (Ctrl+3)", () => ViewAs(FileView.Columns), () => !FilePlace.IsMade(_tab.Place), () => _manner.View == FileView.Columns, space: 0.0)), 660.0);
		Border more = Capsule(
			Spare(ActMenu(0xE8CB, "", "Order and groups", SortMenu), 720.0),
			Choosing ? Act(0xE8F4, "", "New folder (Ctrl+Shift+N)", NewFolder, () => Real) : Spare(Act(0xE72D, "", "Share", Share, () => Any && _front.Picked.All(e => !e.Folder)), 790.0),
			Spare(Act(0xE8A0, "", "Details (Alt+P)", DetailsSwitch, on: () => _detailsOn, space: 0.0), 860.0),
			ActMenu(0xE712, "", "More", MoreMenu));
		more.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		bar.Children.Add(At(Row(views, more), 0, 3));
		Grid search = _macSearch = SearchBox(190.0, 32.0);
		search.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		bar.Children.Add(At(search, 0, 4));
		right.Children.Add(bar);
		_strip.Height = 38.0;
		_tabHolder = _strip;
		_strip.Margin = new Thickness(12.0, 0.0, 10.0, 0.0);
		right.Children.Add(At(_strip, 1));
		Grid middle = Middle(sideToo: false);
		_host.Margin = new Thickness(6.0, 2.0, 2.0, 0.0);
		right.Children.Add(At(middle, 2));
		Grid foot = Columns(double.NaN, -1.0, -1.0);
		foot.Margin = new Thickness(6.0, 0.0, 8.0, 2.0);
		foot.Children.Add(_way);
		_count.Margin = new Thickness(12.0, 0.0, 12.0, 0.0);
		foot.Children.Add(At(_count, 0, 1));
		foot.Children.Add(At(_zoom, 0, 2));
		right.Children.Add(At(foot, 3));
		if (Choosing)
		{
			right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			right.Children.Add(At(PickRow(), 4));
		}
		right.Children.Add(At(_askBox, 2));
		all.Children.Add(At(right, 0, 1));
		_keys.Stand(left ? 20.0 : 18.0, 20.0);   // on the line of the buttons, as far from the top as from the side
		all.Children.Add(At(_keys, 0, 0, 2));
		return all;
	}

	// ----- Windows 11: tabs in the title, the way and the search below them, then the commands

	private Grid Eleven()
	{
		Grid all = Rows(40.0, 46.0, 46.0, double.NaN, 28.0);
		_tabRow = all.RowDefinitions[0];
		all.Background = _look.Glass ? null : _look.Bar;
		Grid title = Columns(double.NaN, 142.0);
		title.Background = _look.Glass ? _look.Side : _look.Strip;
		_strip.Height = 40.0;
		_strip.HorizontalAlignment = HorizontalAlignment.Left;
		_strip.Margin = new Thickness(6.0, 0.0, 0.0, 0.0);
		_tabHolder = _strip;
		title.Children.Add(_strip);
		if (Choosing)
		{
			title.Children.Add(NameLine(14.0));
		}
		title.Children.Add(At(_keys, 0, 1));
		all.Children.Add(title);

		Grid way = Columns(-1.0, double.NaN, -1.0);
		way.Background = _look.Bar;
		StackPanel move = Row(Act(0xE72B, "", "Back (Alt+Left)", Back, () => CanBack), Act(0xE72A, "", "Forward (Alt+Right)", Ahead, () => _tab.Ahead.Count > 0), Act(0xE74A, "", "Up (Alt+Up)", Up, () => FilePlace.Above(_tab.Place) != null), Act(0xE72C, "", "Refresh (F5)", () => Reload()));
		move.Margin = new Thickness(6.0, 0.0, 6.0, 0.0);
		way.Children.Add(move);
		(_way.Height, _way.VerticalAlignment) = (32.0, VerticalAlignment.Center);
		way.Children.Add(At(_way, 0, 1));
		Grid search = SearchBox(228.0, 32.0);
		search.Margin = new Thickness(8.0, 0.0, 10.0, 0.0);
		way.Children.Add(At(search, 0, 2));
		all.Children.Add(At(way, 1));

		Grid commands = Columns(double.NaN, -1.0);
		commands.Background = _look.Bar;
		StackPanel left = Choosing ? Row(
			Act(0xE8F4, "New folder", "New folder (Ctrl+Shift+N)", NewFolder, () => Real), Space(),
			ActMenu(0xE8CB, "Sort", "Order and groups", SortMenu), ActMenu(0xE80A, "View", "View", ViewMenu), ActMenu(0xE712, "", "More", MoreMenu)) : Row(
			ActMenu(0xE710, "New", "New", NewMenu, () => Real), Space(),
			Act(0xE8C6, "", "Cut (Ctrl+X)", Cut, () => Any), Act(0xE8C8, "", "Copy (Ctrl+C)", Copy, () => Any), Act(0xE77F, "", "Paste (Ctrl+V)", Paste, () => Real && DesktopShell.CanPaste()),
			Act(0xE8AC, "", "Rename (F2)", Rename, () => Any), Act(0xE72D, "", "Share", Share, () => Any && _front.Picked.All(e => !e.Folder)), Act(0xE74D, "", "Delete (Delete)", () => Delete(false), () => Any), Space(),
			ActMenu(0xE8CB, "Sort", "Order and groups", SortMenu), Spare(ActMenu(0xE80A, "View", "View", ViewMenu), 640.0), ActMenu(0xE712, "", "More", MoreMenu));
		left.Margin = new Thickness(6.0, 0.0, 0.0, 0.0);
		commands.Children.Add(left);
		StackPanel end = Row(Spare(Act(0xE8A0, "Details", "Details (Alt+P)", DetailsSwitch, on: () => _detailsOn), 760.0));
		end.Margin = new Thickness(0.0, 0.0, 10.0, 0.0);
		commands.Children.Add(At(end, 0, 1));
		all.Children.Add(At(new Border { Background = _look.Bar, BorderBrush = _look.Line, BorderThickness = new Thickness(0.0, 0.0, 0.0, 1.0), Child = commands }, 2));

		Grid middle = Middle(sideToo: true);
		middle.Background = _look.Page;
		all.Children.Add(At(middle, 3));
		all.Children.Add(At(Foot(_look.Bar, line: false), 4));
		all.Children.Add(At(_askBox, 3));
		return all;
	}

	private Grid Foot(Brush under, bool line)
	{
		Grid foot = Columns(double.NaN, -1.0, -1.0);
		foot.Background = under;
		_count.Margin = new Thickness(12.0, 0.0, 12.0, 1.0);
		foot.Children.Add(_count);
		foot.Children.Add(At(_zoom, 0, 1));
		FilesButton list = Act(0xE8FD, "", "As a list", () => ViewAs(FileView.Details), on: () => _manner.View == FileView.Details), icons = Act(0xF0E2, "", "As icons", () => ViewAs(FileView.Icons), on: () => _manner.View == FileView.Icons);
		(list.Height, icons.Height, list.SignSize, icons.SignSize) = (22.0, 22.0, 13.0, 13.0);
		StackPanel views = Row(list, icons);
		views.Margin = new Thickness(0.0, 0.0, 6.0, 0.0);
		foot.Children.Add(At(views, 0, 2));
		if (line)
		{
			foot.Children.Add(At(new Border { BorderBrush = _look.Line, BorderThickness = new Thickness(0.0, 1.0, 0.0, 0.0), IsHitTestVisible = false }, 0, 0, 3));
		}
		return foot;
	}

	// ----- Windows 8.1: the name in the middle of a flat title, words that open menus, the way below

	private Grid EightOne()
	{
		Grid all = Rows(30.0, 25.0, 34.0, 0.0, double.NaN, 24.0);
		_tabRow = all.RowDefinitions[3];
		all.Background = _look.Page;
		Grid title = new Grid { Background = _look.Bar };
		StackPanel quick = Row(new Image { Source = Icon, Width = 16.0, Height = 16.0, Margin = new Thickness(8.0, 0.0, 5.0, 0.0) }, Act(0xE8F4, "", "New folder (Ctrl+Shift+N)", NewFolder, () => Real), Choosing ? null : Act(0xE946, "", "Properties (Alt+Enter)", Properties), Choosing ? null : PlusInBar());
		foreach (FilesButton b in quick.Children.OfType<FilesButton>())
		{
			(b.Height, b.SignSize) = (22.0, 12.0);
		}
		quick.HorizontalAlignment = HorizontalAlignment.Left;
		_title.FontWeight = FontWeights.Normal;
		_title.HorizontalAlignment = HorizontalAlignment.Center;
		_title.Margin = new Thickness(150.0, 0.0, 120.0, 0.0);
		_title.IsHitTestVisible = false;
		title.Children.Add(_title);
		title.Children.Add(quick);
		title.Children.Add(_keys);
		all.Children.Add(title);

		FilesButton Word(string word, Func<ContextMenu> menu, bool filled = false)
		{
			FilesButton b = null!;
			b = new FilesButton(_look, 0, word, word, delegate { Below(menu(), b); }) { Filled = filled, Height = 24.0, Margin = new Thickness(0.0, 0.0, 2.0, 0.0) };
			b.MinWidth = 54.0;
			return b;
		}
		StackPanel words = Choosing ? Row(Word("Sort", SortMenu), Word("View", ViewMenu), Word("More", MoreMenu)) : Row(Word("File", FileMenu81, true), Word("Home", HomeMenu81), Word("Share", ShareMenu81), Word("View", ViewMenu));
		words.VerticalAlignment = VerticalAlignment.Top;
		all.Children.Add(At(new Border { Background = _look.Bar, BorderBrush = _look.Line, BorderThickness = new Thickness(0.0, 0.0, 0.0, 1.0), Child = words }, 1));

		Grid way = Columns(-1.0, double.NaN, -1.0);
		StackPanel move = Row(Act(0xE72B, "", "Back (Alt+Left)", Back, () => CanBack), Act(0xE72A, "", "Forward (Alt+Right)", Ahead, () => _tab.Ahead.Count > 0), Act(0xE74A, "", "Up (Alt+Up)", Up, () => FilePlace.Above(_tab.Place) != null));
		move.Margin = new Thickness(5.0, 0.0, 5.0, 0.0);
		way.Children.Add(move);
		(_way.Height, _way.VerticalAlignment) = (24.0, VerticalAlignment.Center);
		way.Children.Add(At(_way, 0, 1));
		Grid search = SearchBox(210.0, 24.0);
		search.Margin = new Thickness(8.0, 0.0, 8.0, 0.0);
		way.Children.Add(At(search, 0, 2));
		all.Children.Add(At(way, 2));
		_strip.Height = 26.0;
		_strip.Margin = new Thickness(6.0, 0.0, 6.0, 0.0);
		_strip.HorizontalAlignment = HorizontalAlignment.Left;
		_tabHolder = _strip;
		all.Children.Add(At(_strip, 3));
		all.Children.Add(At(Middle(sideToo: true), 4));
		all.Children.Add(At(Foot(_look.Page, line: false), 5));
		all.Children.Add(At(_askBox, 4));
		return all;
	}

	// ----- Windows 7: glass with two round arrows, a bar of words, the details below

	private Grid Seven()
	{
		Grid all = Rows(66.0, 34.0, 0.0, double.NaN, 0.0);
		_tabRow = all.RowDefinitions[2];
		_detailsRow = all.RowDefinitions[4];
		Grid top = Rows(26.0, double.NaN);
		top.Background = _look.Glass ? WindowGlass.Tint(_look.Dark ? Color.FromRgb(0x24, 0x2C, 0x36) : Color.FromRgb(0xC4, 0xD8, 0xEE), _look.Ink) : _look.Strip;
		if (Choosing)
		{
			top.Children.Add(NameLine(10.0));
		}
		top.Children.Add(_keys);
		Grid way = Columns(-1.0, double.NaN, -1.0);
		FilesButton back = Act(0xE72B, "", "Back (Alt+Left)", Back, () => CanBack), ahead = Act(0xE72A, "", "Forward (Alt+Right)", Ahead, () => _tab.Ahead.Count > 0);
		foreach (FilesButton b in new[] { back, ahead })
		{
			(b.Round, b.Width, b.Height, b.SignSize) = (true, 28.0, 28.0, 13.0);
		}
		StackPanel move = Row(back, ahead);
		move.Margin = new Thickness(8.0, 0.0, 8.0, 2.0);
		way.Children.Add(move);
		(_way.Height, _way.VerticalAlignment) = (25.0, VerticalAlignment.Center);
		way.Children.Add(At(_way, 0, 1));
		Grid search = SearchBox(200.0, 25.0);
		search.Margin = new Thickness(8.0, 0.0, 9.0, 0.0);
		way.Children.Add(At(search, 0, 2));
		top.Children.Add(At(way, 1));
		all.Children.Add(top);

		Grid commands = Columns(double.NaN, -1.0);
		FilesButton open = Act(0, "Open", "Open (Enter)", () => OpenPicked(), () => _front.PickedCount > 0), share = Act(0, "Share", "Share", Share, () => Any && _front.Picked.All(e => !e.Folder));
		StackPanel left = Row(Choosing ? ActMenu(0, "Order", "Order and groups", SortMenu) : ActMenu(0, "Organize", "Organize", OrganizeMenu), Choosing ? null : open, Choosing ? null : share, Act(0, "New folder", "New folder (Ctrl+Shift+N)", NewFolder, () => Real));
		left.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		commands.Children.Add(left);
		_count.Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
		StackPanel end = Row(_zoom, Spare(_count, 700.0), Choosing ? null : PlusInBar(), ActMenu(0xF0E2, "", "View", ViewMenu), Act(0xE8A0, "", "Details (Alt+P)", DetailsSwitch, on: () => _detailsOn));
		end.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
		commands.Children.Add(At(end, 0, 1));
		all.Children.Add(At(new Border { Background = _look.Bar, BorderBrush = _look.FieldEdge, BorderThickness = new Thickness(0.0, 1.0, 0.0, 1.0), Child = commands }, 1));
		_strip.Height = 27.0;
		_strip.HorizontalAlignment = HorizontalAlignment.Left;
		_strip.Margin = new Thickness(6.0, 0.0, 6.0, 0.0);
		Border strip = new Border { Background = _look.Page, Child = _strip };
		_tabHolder = strip;
		all.Children.Add(At(strip, 2));
		Grid middle = Middle(sideToo: true);
		middle.Background = _look.Page;
		all.Children.Add(At(middle, 3));
		Border details = new Border { Background = _look.Bar, BorderBrush = _look.FieldEdge, BorderThickness = new Thickness(0.0, 1.0, 0.0, 0.0), Child = _details };
		_detailsHolder = details;
		all.Children.Add(At(details, 4));
		all.Children.Add(At(_askBox, 3));
		return all;
	}

	// ----- a question, in the window itself

	private void Ask(string text, string yes, Action act)
	{
		TextBlock t = Text(text, 13.0, _look.Ink);
		t.TextWrapping = TextWrapping.Wrap;
		t.TextTrimming = TextTrimming.None;
		FilesButton no = new FilesButton(_look, 0, "Cancel", "Cancel", EndAsk), go = new FilesButton(_look, 0, yes, yes, delegate
		{
			EndAsk();
			act();
		}) { On = true };
		(no.Margin, go.Margin) = (new Thickness(4.0, 0.0, 0.0, 0.0), new Thickness(14.0, 0.0, 0.0, 0.0));
		foreach (FilesButton b in new[] { no, go })
		{
			b.Focusable = true;
			DockPanel.SetDock(b, Dock.Right);
		}
		DockPanel d = new DockPanel();
		d.Children.Add(no);
		d.Children.Add(go);
		d.Children.Add(t);
		_askBox.Child = d;
		_askBox.Visibility = Visibility.Visible;
		no.Focus();
	}

	private void EndAsk()
	{
		_askBox.Child = null;
		_askBox.Visibility = Visibility.Collapsed;
		_front.TakeKeys();
	}
}
