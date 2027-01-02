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
	// (with reduced motion the new design of the macOS style keeps this way too: then nothing grows, and only the fade is left)
	internal static bool On => Look.Premium && (Motion.AllowScale || Motion.Still && Motion.Enabled);

	// The tests: they turn the pictures themselves.
	internal static bool QaStill;

	private sealed class Move
	{
		internal readonly ScaleTransform Size = new ScaleTransform(1.0, 1.0);

		internal Spring K = new Spring(1.0, 0.2, 1.0, 0.002), See = new Spring(1.0, 0.2, 1.0, 0.01);

		internal Action? Done;

		internal bool Going;

		internal bool Unseen;   // gone, and its window goes in a moment: what goes along stays away as well

		internal Func<double, bool> Turn = null!;

		internal DispatcherTimer? Late;

		internal Action? With;   // what goes along with it: its shadow

		internal nint Passed;   // the window that lets the mouse through while this goes

		internal double Flat = 1.0;   // how much faster its height grows than its width (out of a button: both begin as the button)

		internal FrameworkElement[]? Inner;   // what is written on it comes a moment after the body

		internal void Say(double seen)
		{
			foreach (FrameworkElement e in Inner ?? Array.Empty<FrameworkElement>())
			{
				e.Opacity = seen;
			}
		}

		internal readonly Spring Written = new Spring(1.0, 0.2, 1.0, 0.01);

		internal double Since;

		internal RimBorder? Body;   // it alone grows, and what is written on it goes along as large as it is

		internal readonly TranslateTransform Along = new TranslateTransform(), Beat = new TranslateTransform();

		internal bool Moving => !K.Resting || !See.Resting || Inner != null && !Written.Resting;
	}

	private const double Later = 0.04;

	private static readonly DependencyProperty MoveProperty = DependencyProperty.RegisterAttached("Move", typeof(Move), typeof(Bloom), new PropertyMetadata(null));

	// Something moves this way for the first time (for a shadow that was there before that).
	internal static event Action? Began;

	private static Move Of(FrameworkElement root)
	{
		bool first = false;
		if (root.GetValue(MoveProperty) is Move m)
		{
			if (m.Body != null || ReferenceEquals(root.RenderTransform, m.Size) || root.RenderTransform is TransformGroup g && g.Children.Contains(m.Size))
			{
				return m;
			}
			// (something else has moved it since, in another style)
		}
		else
		{
			m = Made(root);
			first = true;
		}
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
		if (first)
		{
			Began?.Invoke();
		}
		return m;
	}

	private static Move Made(FrameworkElement root)
	{
		Move m = new Move();
		m.Turn = dt => Step(root, m, dt);
		root.SetValue(MoveProperty, m);
		return m;
	}

	// from: the point it grows out of, in its own coordinates, and it may lie outside. small: the size it begins with. now: the
	// same in the new design of the macOS style, which has one spring for all panels (Panel) and one for all that go (Leave).
	// light: the seconds of its fade there. inner: what is written on it, which comes a little later. shape: the button it grows out
	// of, as it sees it, its width and its height each from the button's. body: for a panel
	// that is too large to be made smaller for each picture: only the outline of its body grows, over glass that stays where it is, and
	// inner goes along as large as it is.
	internal static void Open(FrameworkElement? root, Point from, double small = 0.9, double time = 0.30, double damping = 0.80, double now = 0.90, MacSpring? how = null, double? light = null, FrameworkElement[]? inner = null, Rect? shape = null, RimBorder? body = null)
	{
		if (root == null)
		{
			return;
		}
		if (body != null && (root.GetValue(MoveProperty) as Move)?.Body == null)
		{
			Move to = root.GetValue(MoveProperty) as Move ?? Made(root);
			if (ReferenceEquals(root.RenderTransform, to.Size))
			{
				root.ClearValue(UIElement.RenderTransformProperty);   // (it was moved as a whole before, in another design)
			}
			to.Body = body;
			body.RenderTransform = to.Beat;
			Began?.Invoke();
		}
		Move m = Of(root);
		m.Late?.Stop();
		m.Done = null;
		bool turned = m.Going;   // (closed and opened again before it was gone)
		m.Going = m.Unseen = false;
		Pass(root, m, false);
		root.BeginAnimation(UIElement.OpacityProperty, null);
		if (!On)
		{
			Rest(root);
			return;
		}
		double w = root.ActualWidth, h = root.ActualHeight;
		if (MacTokens.NewNow)
		{
			MacSprings s = MacTokens.Now.Springs;
			if (!turned && !(m.Moving && m.See.Value > 0.0 && root.Opacity > 0.0))
			{
				(m.Flat, m.Since) = (1.0, 0.0);
				if (shape is Rect b && b.Width > 0.0 && b.Width < w && b.Height > 0.0 && b.Height < h)
				{
					double wide = b.Width / w, high = b.Height / h;
					(now, m.Flat) = (wide, (1.0 - high) / (1.0 - wide));
					(m.Size.CenterX, m.Size.CenterY) = (b.X / (1.0 - wide), b.Y / (1.0 - high));
				}
				else
				{
					m.Size.CenterX = Math.Clamp(from.X, -40.0, w + 40.0);
					m.Size.CenterY = Math.Clamp(from.Y, -40.0, h + 40.0);
				}
				m.K = new Spring(Motion.Still ? 1.0 : now, s.Panel, 0.0008);
				m.See = new Spring(0.0, s.Panel, 0.01);
				m.Say(1.0);
				m.Inner = Motion.Still ? null : inner;
				m.Written.Jump(0.0);
			}
			// (else it turns round where it is, and round the point it grew from: another one would make it jump aside)
			m.K.To(1.0, how ?? s.Panel);
			m.See.Fade(1.0, Motion.Still ? s.FadeIn : light ?? s.FadeIn);
			m.Written.Fade(1.0, s.FadeIn);
			Run(root, m);
			return;
		}
		m.Flat = 1.0;
		m.Size.CenterX = Math.Clamp(from.X, -40.0, w + 40.0);
		m.Size.CenterY = Math.Clamp(from.Y, -40.0, h + 40.0);
		double k = turned ? m.K.Value : small, see = turned ? m.See.Value : 0.0;
		m.K = new Spring(k, time * Motion.Factor, damping, 0.0008) { Target = 1.0, Speed = turned ? m.K.Speed : 0.0 };
		m.See = new Spring(see, 0.12 * Motion.Factor, 1.0, 0.01) { Target = 1.0 };
		Run(root, m);
	}

	internal static void Close(FrameworkElement? root, Action done, double small = 0.95, double now = 0.95)
	{
		if (root == null || !On)
		{
			done();
			return;
		}
		Move m = Of(root);
		m.Done = done;
		m.Going = true;
		m.Unseen = false;
		root.BeginAnimation(UIElement.OpacityProperty, null);
		if (MacTokens.NewNow)
		{
			MacSprings s = MacTokens.Now.Springs;
			m.K.To(Motion.Still ? m.K.Value : Math.Min(now, m.K.Value), s.Leave);   // (let go while it was still small: it does not go on growing)
			m.See.Fade(0.0, s.FadeOut);
			Pass(root, m, true);
		}
		else
		{
			m.K = new Spring(m.K.Value, 0.24 * Motion.Factor, 1.0, 0.0008) { Target = small, Speed = Math.Min(0.0, m.K.Speed) };
			m.See = new Spring(m.See.Value, 0.15 * Motion.Factor, 1.0, 0.02) { Target = 0.0 };
		}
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

	// While it goes, the mouse reaches what lies behind it: no click is lost on something that is hardly there any more. (Only for
	// a window that the desktop shines through, and not for one that lets the mouse through all the time.)
	private static void Pass(FrameworkElement root, Move m, bool on)
	{
		if (!on)
		{
			if (m.Passed != 0)
			{
				SetWindowLongPtrW(m.Passed, -20, GetWindowLongPtrW(m.Passed, -20) & ~(nint)0x20);
				m.Passed = 0;
			}
			return;
		}
		if (m.Passed == 0 && PresentationSource.FromVisual(root) is System.Windows.Interop.HwndSource { Handle: nint h and not 0 } && GetWindowLongPtrW(h, -20) is nint has && (has & 0x80020) == 0x80000)
		{
			m.Passed = h;
			SetWindowLongPtrW(h, -20, has | 0x20);
		}
	}

	// The same a moment before it begins to go: what was chosen in it still shows that it was, and the next click is meant for what comes.
	internal static void LetThrough(FrameworkElement root)
	{
		if (root.GetValue(MoveProperty) is Move m)
		{
			Pass(root, m, true);
		}
	}

	internal static bool QaPasses(FrameworkElement root) => root.GetValue(MoveProperty) is Move { Passed: not 0 };

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern nint GetWindowLongPtrW(nint window, int what);

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern nint SetWindowLongPtrW(nint window, int what, nint value);

	// It stays as large as it is just then, and whoever asks for that fades it: a menu that is let go while it still grows.
	internal static void Hold(FrameworkElement root)
	{
		if (root.GetValue(MoveProperty) is Move { Moving: true } m)
		{
			Frames.Stop(m.Turn);
			m.K.Jump(m.K.Value);
			m.See.Jump(m.See.Value);
			m.Written.Jump(m.Written.Value);
			Free(root, m);
		}
	}

	internal static bool Going(FrameworkElement root) => root.GetValue(MoveProperty) is Move { Going: true };

	// Whether this thing, or what it lies in, is on its way out, or is gone and only its window is still there.
	internal static bool Leaving(FrameworkElement of)
	{
		for (DependencyObject? d = of; d != null; d = VisualTreeHelper.GetParent(d))
		{
			if (d is FrameworkElement root && root.GetValue(MoveProperty) is Move m)
			{
				return m.Going || m.Unseen;
			}
		}
		return false;
	}

	// Whole and still. unseen: as it will be the next time, but nothing of it is to be seen before that (its shadow would stand
	// there alone until the window is hidden).
	internal static void Rest(FrameworkElement? root, bool unseen = false)
	{
		if (root?.GetValue(MoveProperty) is Move m)
		{
			Frames.Stop(m.Turn);
			m.Late?.Stop();
			m.Going = false;
			m.Unseen = unseen;
			m.Done = null;
			Pass(root, m, false);
			m.K.Jump(1.0);
			m.See.Jump(1.0);
			m.Size.ScaleX = m.Size.ScaleY = 1.0;
			root.Opacity = unseen ? 0.0 : 1.0;
			Shape(root, m);
			if (m.Inner != null)
			{
				m.Written.Jump(1.0);
				m.Say(1.0);
			}
			Free(root, m);
			m.Inner = null;
			m.With?.Invoke();
		}
	}

	// What moves around this thing (the thing itself, or what it lies in), and how: its size, the point it grows from as of sees
	// it, and how much of it is seen. with: called for each of its pictures, until somebody else asks for that.
	internal static (double Wide, double High, Point From, double Seen)? Around(FrameworkElement of, Action? with)
	{
		for (DependencyObject? d = of; d != null; d = VisualTreeHelper.GetParent(d))
		{
			if (d is FrameworkElement root && root.GetValue(MoveProperty) is Move m)
			{
				if (with != null)
				{
					m.With = with;
				}
				Point at = ReferenceEquals(root, of) ? default : of.TranslatePoint(default, root);
				return (m.Size.ScaleX, m.Size.ScaleY, new Point(m.Size.CenterX - at.X, m.Size.CenterY - at.Y), m.Unseen ? 0.0 : m.Moving || m.Going ? (m.Body != null ? root.Opacity * Math.Clamp(m.See.Value, 0.0, 1.0) : root.Opacity) : 1.0);
			}
		}
		return null;
	}

	private static void Run(FrameworkElement root, Move m)
	{
		if (m.Body != null)
		{
			foreach (FrameworkElement e in m.Inner ?? Array.Empty<FrameworkElement>())
			{
				e.RenderTransform = m.Along;
			}
		}
		else if (Pictures && root.CacheMode == null)
		{
			double dpi = PresentationSource.FromVisual(root)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
			root.CacheMode = new BitmapCache(dpi);
			foreach (FrameworkElement e in m.Inner ?? Array.Empty<FrameworkElement>())
			{
				e.CacheMode = new BitmapCache(dpi);   // (while it gets its light the picture of the whole is made anew each time: from this, and not from every sign and letter)
			}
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
		m.Size.ScaleX = m.K.Value;
		m.Size.ScaleY = 1.0 - (1.0 - m.K.Value) * m.Flat;
		if (m.Body != null)
		{
			root.Opacity = 1.0;
			Shape(root, m);
			m.Say(m.Written.Value * Math.Clamp(m.See.Value, 0.0, 1.0));
		}
		else
		{
			root.Opacity = Math.Clamp(m.See.Value, 0.0, 1.0);
			m.Say(m.Written.Value);
		}
		m.With?.Invoke();
	}

	// The body gets its outline and its light, and the middle of what is written stays over the middle of the body. No layer is laid
	// over the whole (that alone cost the processor every second picture at 144 Hz), and nothing is a picture that is laid over the
	// glass: dots that the light shines through cost ten times as much as the letters and signs themselves.
	private static void Shape(FrameworkElement root, Move m)
	{
		if (m.Body is not RimBorder body)
		{
			return;
		}
		Point at = body.TranslatePoint(default, root), from = new Point(m.Size.CenterX - at.X, m.Size.CenterY - at.Y);
		body.Grow(m.Size.ScaleX, m.Size.ScaleY, from, Math.Clamp(m.See.Value, 0.0, 1.0));
		// (by whole dots of the screen: the letters stay sharp)
		double k = PresentationSource.FromVisual(root)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
		m.Along.X = Math.Round((from.X - body.ActualWidth * 0.5) * (1.0 - m.Size.ScaleX) * k) / k;
		m.Along.Y = Math.Round((from.Y - body.ActualHeight * 0.5) * (1.0 - m.Size.ScaleY) * k) / k;
		// A picture in which only a drawing has changed, and no place, comes 20 to 35 ms after the one before it: WPF then waits for a clock
		// of its own instead of the screen. So the body also has a place that changes, by far less than anybody can see.
		m.Beat.X = m.Moving || m.Going ? (m.Beat.X > 0.0 ? 0.0 : 0.0005) : 0.0;
	}

	private static bool Step(FrameworkElement root, Move m, double dt)
	{
		if (Motion.Still && m.Going)
		{
			m.K.Jump(m.K.Value);   // (less motion was asked for while it goes: it goes on as it is)
		}
		bool more = m.K.Step(dt) | m.See.Step(dt);
		if (m.Inner != null && !m.Going)   // (what goes does not get more to read on its way)
		{
			m.Since += dt;
			more |= m.Since < Later || m.Written.Step(Math.Min(dt, m.Since - Later));
		}
		if (m.Going && m.See.Value < (MacTokens.NewNow ? 0.001 : 0.03))
		{
			Gone(root, m);
			return m.See.Target != 0.0 && m.Moving;   // (what it told has opened it again: then it goes on)
		}
		Show(root, m);
		if (!more)
		{
			Free(root, m);
		}
		return more;
	}

	// It stands: it is drawn as it is again, and not as a picture of itself.
	private static void Free(FrameworkElement root, Move m)
	{
		root.ClearValue(UIElement.CacheModeProperty);
		foreach (FrameworkElement e in m.Inner ?? Array.Empty<FrameworkElement>())
		{
			e.ClearValue(UIElement.CacheModeProperty);
		}
		m.Beat.X = 0.0;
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

	// The thing inside that comes and goes this way.
	internal static FrameworkElement? QaIn(DependencyObject of)
	{
		if (of is FrameworkElement e && e.GetValue(MoveProperty) is Move)
		{
			return e;
		}
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(of); i++)
		{
			if (QaIn(VisualTreeHelper.GetChild(of, i)) is FrameworkElement found)
			{
				return found;
			}
		}
		return null;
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
	// (the new design of the macOS style: in a tenth of a second, a little faster than that fade, which has a time of its own)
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
					if (MacTokens.NewNow && p.PopupAnimation == PopupAnimation.Fade)
					{
						Hold(menu);
						Springs.Fade(menu, 0.0);
					}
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
