#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// The small pictures of the registry and the policies, drawn here in the manner of the window.
internal static class RegArt
{
	private static readonly Dictionary<(string, StyleKind, bool), ImageSource> Made = new Dictionary<(string, StyleKind, bool), ImageSource>();

	private static Color Hex(uint c, byte a = 0xFF) => Color.FromArgb(a, (byte)(c >> 16), (byte)(c >> 8), (byte)c);

	private static Brush Solid(uint c, byte a = 0xFF)
	{
		SolidColorBrush b = new SolidColorBrush(Hex(c, a));
		b.Freeze();
		return b;
	}

	private static ImageSource Make(string what, FilesLook l, Action<DrawingContext> draw)
	{
		if (!Made.TryGetValue((what, l.Kind, l.Dark), out ImageSource? have))
		{
			DrawingGroup g = new DrawingGroup();
			using (DrawingContext dc = g.Open())
			{
				dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, 16.0, 16.0));
				draw(dc);
			}
			DrawingImage image = new DrawingImage(g);
			image.Freeze();
			Made[(what, l.Kind, l.Dark)] = have = image;
		}
		return have;
	}

	internal static ImageSource Folder(FilesLook l) => Make("folder", l, dc =>
	{
		if (l.Mac && l.SignPen != null)
		{
			dc.PushTransform(new ScaleTransform(16.0 / 18.0, 16.0 / 18.0));
			FilesSigns.Draw(dc, null, new Point(0.0, 0.0), l.Sign, l.SignPen);
			dc.Pop();
			return;
		}
		bool flat = l.Kind == StyleKind.Windows81;
		dc.DrawGeometry(Solid(flat ? 0xE3AE3Fu : 0xD9982Bu), null, Geometry.Parse("M1,4 A1,1 0 0 1 2,3 H5.6 L7.2,4.6 H14 A1,1 0 0 1 15,5.6 V12.5 A1,1 0 0 1 14,13.5 H2 A1,1 0 0 1 1,12.5 Z"));
		Brush front = flat ? Solid(0xF7D27Au) : new LinearGradientBrush(Hex(0xFFE08Au), Hex(0xF4BD4Cu), 90.0);
		dc.DrawRoundedRectangle(front, null, new Rect(1.0, 6.0, 14.0, 7.5), flat ? 0.0 : 1.0, flat ? 0.0 : 1.0);
	});

	// What kind of value it is, at a glance: letters or numbers.
	internal static ImageSource Tile(FilesLook l, bool text) => Make(text ? "ab" : "01", l, dc =>
	{
		uint ink = text ? l.Dark ? 0xF0A868u : 0xB2590Fu : l.Dark ? 0x86B8F2u : 0x1F62B0u;
		double r = l.Kind switch { StyleKind.Mac => 4.5, StyleKind.Windows11 => 3.5, StyleKind.Windows7 => 2.0, _ => 0.0 };
		dc.DrawRoundedRectangle(Solid(ink, l.Dark ? (byte)0x2C : (byte)0x22), null, new Rect(0.0, 1.0, 16.0, 14.0), r, r);
		FormattedText t = new FormattedText(text ? "ab" : "01", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, l.Strong, 9.5, Solid(ink), 1.0);
		dc.DrawText(t, new Point((16.0 - t.Width) / 2.0, 8.0 - t.Height / 2.0 - 0.3));
	});

	// The state of a policy: a ring, a green tick, a red stroke.
	internal static ImageSource State(FilesLook l, int state) => Make("state" + state, l, dc =>
	{
		if (state == 0)
		{
			dc.DrawEllipse(null, new Pen(l.Ink2, 1.1) { }, new Point(8.0, 8.0), 4.2, 4.2);
			return;
		}
		dc.DrawEllipse(Solid(state == 1 ? l.Dark ? 0x4E9F4Au : 0x3A8A36u : l.Dark ? 0xC2564Au : 0xBE4335u), null, new Point(8.0, 8.0), 6.5, 6.5);
		Pen p = new Pen(Brushes.White, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
		dc.DrawGeometry(null, p, Geometry.Parse(state == 1 ? "M5.2,8.2 L7.2,10.2 L10.9,6" : "M5.3,8 H10.7"));
	});
}

// The line between two parts of a page, which can be dragged. Lying: between an upper and a lower part.
internal sealed class RegGrip : FrameworkElement
{
	private readonly FilesLook _look;

	private readonly bool _lying;

	private double _from, _was;

	internal Func<double> Now = () => 0.0;

	internal Action<double> To = delegate { };   // the size of the part below it or right of it

	internal Action? Kept;

	internal RegGrip(FilesLook look, bool lying)
	{
		(_look, _lying) = (look, lying);
		Cursor = lying ? Cursors.SizeNS : Cursors.SizeWE;
		if (lying)
		{
			Height = 8.0;
		}
		else
		{
			Width = 8.0;
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
		if (_lying)
		{
			dc.DrawRectangle(_look.Line, null, new Rect(0.0, 3.0, ActualWidth, 1.0));
		}
		else
		{
			dc.DrawRectangle(_look.Line, null, new Rect(3.0, 0.0, 1.0, ActualHeight));
		}
		if (IsMouseOver || IsMouseCaptured)
		{
			dc.PushOpacity(IsMouseCaptured ? 0.9 : 0.5);
			dc.DrawRoundedRectangle(_look.Ink2, null, _lying ? new Rect(8.0, 2.0, Math.Max(0.0, ActualWidth - 16.0), 3.0) : new Rect(2.0, 8.0, 3.0, Math.Max(0.0, ActualHeight - 16.0)), 1.5, 1.5);
			dc.Pop();
		}
	}

	protected override void OnMouseEnter(MouseEventArgs e) => InvalidateVisual();

	protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();

	private double At(MouseEventArgs e) => e.GetPosition((IInputElement)Window.GetWindow(this)) is Point p ? _lying ? p.Y : p.X : 0.0;

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		e.Handled = true;
		(_from, _was) = (At(e), Now());
		CaptureMouse();
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		if (IsMouseCaptured)
		{
			To(_was - (At(e) - _from));
		}
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		ReleaseMouseCapture();
		Kept?.Invoke();
		InvalidateVisual();
	}
}

// A box with a tick and a word, or one of several (round).
internal sealed class RegTick : System.Windows.Controls.Primitives.ToggleButton
{
	private readonly FilesLook _look;

	private readonly string _word;

	private readonly bool _round;

	internal RegTick(FilesLook look, string word, bool on, bool round = false, bool quiet = false)
	{
		(_look, _word, _round, IsChecked) = (look, word, round, on);
		(OverridesDefaultStyle, Focusable, MinHeight, MinWidth, Cursor, FocusVisualStyle, Background) = (true, true, 28.0, 0.0, Cursors.Hand, null, Brushes.Transparent);
		Template = new ControlTemplate(typeof(RegTick));
		HorizontalAlignment = HorizontalAlignment.Left;
		System.Windows.Automation.AutomationProperties.SetName(this, word);
		System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this, true);
		Checked += delegate { InvalidateVisual(); };
		Unchecked += delegate { InvalidateVisual(); };
		IsKeyboardFocusedChanged += delegate { InvalidateVisual(); };
	}

	protected override void OnToggle()
	{
		if (!_round || IsChecked != true)
		{
			base.OnToggle();
		}
	}

	private OneLine[] Words(double room) => OneLine.Wrap(_word, _look.Face, 13.0, _look.Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip, room, 4);

	protected override Size MeasureOverride(Size available)
	{
		double room = double.IsInfinity(available.Width) ? 2000.0 : Math.Max(40.0, available.Width - 26.0), w = 0.0, h = 0.0;
		foreach (OneLine l in Words(room))
		{
			(w, h) = (Math.Max(w, l.Width), h + l.Height);
		}
		return new Size(Math.Min(available.Width, Math.Ceiling(w) + 26.0), Math.Max(28.0, h + 8.0));
	}

	protected override void OnRender(DrawingContext dc)
	{
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
		bool on = IsChecked == true;
		double r = _round ? 8.0 : _look.Kind switch { StyleKind.Mac => 4.5, StyleKind.Windows11 => 3.0, StyleKind.Windows7 => 1.5, _ => 0.0 };
		Rect box = new Rect(0.5, 6.5, 15.0, 15.0);
		dc.PushOpacity(IsEnabled ? 1.0 : 0.4);
		dc.DrawRoundedRectangle(on ? _look.Accent : _look.Field, new Pen(on ? _look.Accent : _look.Ink2, 1.0), box, r, r);
		if (IsKeyboardFocused)
		{
			dc.DrawRoundedRectangle(null, new Pen(_look.Ink, 1.0) { DashStyle = DashStyles.Dot }, new Rect(-2.0, 4.0, 20.0, 20.0), r + 2.0, r + 2.0);
		}
		if (on && _round)
		{
			dc.DrawEllipse(Brushes.White, null, new Point(8.0, 14.0), 3.0, 3.0);
		}
		else if (on)
		{
			dc.DrawGeometry(null, new Pen(Brushes.White, 1.7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Geometry.Parse("M4.4,14.2 L7,16.8 L11.8,11.4"));
		}
		double y = 5.0;
		foreach (OneLine l in Words(Math.Max(40.0, ActualWidth - 25.0)))
		{
			l.Draw(dc, 24.0, Math.Round(y));
			y += l.Height;
		}
		dc.Pop();
	}
}
