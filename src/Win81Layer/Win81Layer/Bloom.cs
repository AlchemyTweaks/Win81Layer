#nullable enable

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// How panels, menus and cards come and go: out of the thing that was clicked and back into it, on springs, so that one closed
// while it is still opening turns round where it is. While it moves it is one picture that is made bigger, not drawn anew.
internal static class Bloom
{
	internal static bool On => Look.Premium && Motion.AllowScale;

	// The tests: they turn the pictures themselves.
	internal static bool QaStill;

	private sealed class Move
	{
		internal readonly ScaleTransform Size = new ScaleTransform(1.0, 1.0);

		internal Spring K = new Spring(1.0, 0.2, 1.0, 0.002), See = new Spring(1.0, 0.2, 1.0, 0.01);

		internal Action? Done;

		internal bool Going;

		internal Func<double, bool> Turn = null!;

		internal DispatcherTimer? Late;
	}

	private static readonly DependencyProperty MoveProperty = DependencyProperty.RegisterAttached("Move", typeof(Move), typeof(Bloom), new PropertyMetadata(null));

	private static Move Of(FrameworkElement root)
	{
		if (root.GetValue(MoveProperty) is Move m)
		{
			return m;
		}
		m = new Move();
		m.Turn = dt => Step(root, m, dt);
		root.SetValue(MoveProperty, m);
		// (a slide the element already has stays what it is)
		Transform own = root.RenderTransform;
		if (own == null || own is MatrixTransform { Matrix.IsIdentity: true })
		{
			root.RenderTransform = m.Size;
		}
		else
		{
			root.RenderTransform = new TransformGroup { Children = { m.Size, own } };
		}
		return m;
	}

	// from: the point it grows out of, in its own coordinates, and it may lie outside. small: the size it begins with.
	internal static void Open(FrameworkElement? root, Point from, double small = 0.9, double time = 0.30, double damping = 0.80)
	{
		if (root == null)
		{
			return;
		}
		Move m = Of(root);
		m.Late?.Stop();
		m.Done = null;
		bool turned = m.Going;   // (closed and opened again before it was gone)
		m.Going = false;
		root.BeginAnimation(UIElement.OpacityProperty, null);
		if (!On)
		{
			Rest(root);
			return;
		}
		double w = root.ActualWidth, h = root.ActualHeight;
		m.Size.CenterX = Math.Clamp(from.X, -40.0, w + 40.0);
		m.Size.CenterY = Math.Clamp(from.Y, -40.0, h + 40.0);
		double k = turned ? m.K.Value : small, see = turned ? m.See.Value : 0.0;
		m.K = new Spring(k, time * Motion.Factor, damping, 0.0008) { Target = 1.0, Speed = turned ? m.K.Speed : 0.0 };
		m.See = new Spring(see, 0.12 * Motion.Factor, 1.0, 0.01) { Target = 1.0 };
		Run(root, m);
	}

	internal static void Close(FrameworkElement? root, Action done, double small = 0.95)
	{
		if (root == null || !On)
		{
			done();
			return;
		}
		Move m = Of(root);
		m.Done = done;
		m.Going = true;
		root.BeginAnimation(UIElement.OpacityProperty, null);
		m.K = new Spring(m.K.Value, 0.24 * Motion.Factor, 1.0, 0.0008) { Target = small, Speed = Math.Min(0.0, m.K.Speed) };
		m.See = new Spring(m.See.Value, 0.15 * Motion.Factor, 1.0, 0.02) { Target = 0.0 };
		// (no pictures, as on a locked screen: it goes all the same)
		m.Late ??= new DispatcherTimer(TimeSpan.FromMilliseconds(500.0), DispatcherPriority.Normal, delegate
		{
			m.Late!.Stop();
			if (m.Going)
			{
				Gone(root, m);
			}
		}, root.Dispatcher);
		m.Late.Stop();
		m.Late.Start();
		Run(root, m);
	}

	internal static bool Going(FrameworkElement root) => root.GetValue(MoveProperty) is Move { Going: true };

	// Whole and still.
	internal static void Rest(FrameworkElement? root)
	{
		if (root?.GetValue(MoveProperty) is Move m)
		{
			Frames.Stop(m.Turn);
			m.Late?.Stop();
			m.Going = false;
			m.Done = null;
			m.K.Jump(1.0);
			m.See.Jump(1.0);
			m.Size.ScaleX = m.Size.ScaleY = 1.0;
			root.Opacity = 1.0;
			root.ClearValue(UIElement.CacheModeProperty);
		}
	}

	private static void Run(FrameworkElement root, Move m)
	{
		if (Pictures && root.CacheMode == null)
		{
			double dpi = PresentationSource.FromVisual(root)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
			root.CacheMode = new BitmapCache(dpi);
		}
		Show(root, m);
		if (!QaStill)
		{
			Frames.Run(m.Turn);
		}
	}

	internal static bool Pictures = true;

	private static void Show(FrameworkElement root, Move m)
	{
		m.Size.ScaleX = m.Size.ScaleY = m.K.Value;
		root.Opacity = Math.Clamp(m.See.Value, 0.0, 1.0);
	}

	private static bool Step(FrameworkElement root, Move m, double dt)
	{
		bool more = m.K.Step(dt) | m.See.Step(dt);
		if (m.Going && m.See.Value < 0.03)
		{
			Gone(root, m);
			return false;
		}
		Show(root, m);
		if (!more)
		{
			root.ClearValue(UIElement.CacheModeProperty);
		}
		return more;
	}

	private static void Gone(FrameworkElement root, Move m)
	{
		Action? done = m.Done;
		root.Opacity = 0.0;
		m.Going = false;
		m.Done = null;
		done?.Invoke();
		if (!m.Going && m.See.Target == 0.0)   // (not opened again by what it told)
		{
			Rest(root);
		}
	}

	internal static (double Size, double Opacity) QaStep(FrameworkElement root, double dt)
	{
		Move m = Of(root);
		m.Turn(dt);
		return (m.Size.ScaleX, root.Opacity);
	}

	// The menu was put somewhere else after it had begun: it still grows from the pointer.
	internal static void From(FrameworkElement root, Point p)
	{
		if (root.GetValue(MoveProperty) is Move m)
		{
			m.Size.CenterX = Math.Clamp(p.X, 0.0, root.ActualWidth);
			m.Size.CenterY = Math.Clamp(p.Y, 0.0, root.ActualHeight);
		}
	}

	// How far the growing has moved an element's corner, in its own coordinates.
	internal static Vector Aside(Transform t) => t switch
	{
		TranslateTransform s => new Vector(s.X, s.Y),
		ScaleTransform s => new Vector(s.CenterX * (1.0 - s.ScaleX), s.CenterY * (1.0 - s.ScaleY)),
		TransformGroup g => Sum(g),
		_ => default
	};

	private static Vector Sum(TransformGroup g)
	{
		Vector v = default;
		foreach (Transform t in g.Children)
		{
			v += Aside(t);
		}
		return v;
	}

	// Where the middle of what was clicked is, as root sees it. Both have to be on the screen.
	internal static Point Middle(FrameworkElement root, FrameworkElement? of)
	{
		try
		{
			if (of != null && PresentationSource.FromVisual(of) != null)
			{
				Point p = root.PointFromScreen(of.PointToScreen(new Point(of.ActualWidth * 0.5, of.ActualHeight * 0.5)));
				return Fair(root, p);
			}
		}
		catch (InvalidOperationException)
		{
		}
		return new Point(root.ActualWidth * 0.5, root.ActualHeight);
	}

	internal static Point Pointer(FrameworkElement root)
	{
		System.Drawing.Point c = System.Windows.Forms.Cursor.Position;
		return Fair(root, root.PointFromScreen(new Point(c.X, c.Y)));
	}

	// (seen through a size it no longer has)
	private static Point Fair(FrameworkElement root, Point p) => double.IsFinite(p.X + p.Y) ? p : new Point(root.ActualWidth * 0.5, root.ActualHeight * 0.5);

	// ----- menus

	// Windows Presentation Foundation can fade a popup that closes; it only has to be told once it is open.
	internal static void FadeAway(ContextMenu menu)
	{
		if (On && menu.Parent is Popup { AllowsTransparency: true } p)
		{
			p.PopupAnimation = PopupAnimation.Fade;
			// (its shadow goes with it; Closed only comes when it is all over)
			System.ComponentModel.DependencyPropertyDescriptor open = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ContextMenu.IsOpenProperty, typeof(ContextMenu));
			EventHandler? shut = null;
			shut = (_, _) =>
			{
				if (!menu.IsOpen)
				{
					open.RemoveValueChanged(menu, shut);
					RimBorder.Sink(menu);
				}
			};
			open.AddValueChanged(menu, shut);
		}
	}

	internal static void AtOnce(ContextMenu? menu)
	{
		if (menu?.Parent is Popup p)
		{
			p.PopupAnimation = PopupAnimation.None;
		}
	}

	// A line that was chosen: its menu is gone at once, before what it does begins.
	internal static void Hook()
	{
		EventManager.RegisterClassHandler(typeof(MenuItem), UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((s, _) => Chosen(s as MenuItem)));
		EventManager.RegisterClassHandler(typeof(MenuItem), UIElement.PreviewKeyDownEvent, new KeyEventHandler((s, e) =>
		{
			if (e.Key is Key.Enter or Key.Space || e.SystemKey != Key.None || e.Key is >= Key.A and <= Key.Z)
			{
				Chosen(s as MenuItem);
			}
		}));
		EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.ClosedEvent, new RoutedEventHandler((s, _) =>
		{
			if (s is ContextMenu menu)
			{
				menu.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
				{
					if (!menu.IsOpen)
					{
						AtOnce(menu);
					}
				}));
			}
		}));
	}

	private static void Chosen(MenuItem? item)
	{
		if (item == null || item.Role is MenuItemRole.SubmenuHeader or MenuItemRole.TopLevelHeader)
		{
			return;
		}
		ItemsControl? up = item;
		while (up is MenuItem)
		{
			up = ItemsControl.ItemsControlFromItemContainer(up);
		}
		AtOnce(up as ContextMenu);
	}
}
