#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// THE PIECES A CARD IS MADE OF. A view says what is on the card; the pieces and the frame look as the style wants.
//
// A new kind: a class from WidgetView with Build (the content for Size and Room), Refresh (puts what is new into it) and Next (when it
// wants to be refreshed; long.MaxValue: never by itself), and one line in WidgetKind.All. The frame around it is made by
// WidgetFrame: margins, the title row (Windows 11), the name at the foot (8.1), a head on a Mac and in Windows 7 when Titled.
// So a view sets no outer margins, draws no title and never asks for the style; it fills Room.
//
// In a view:
//   Room                    what the frame leaves for the content, in DIP. (Small: about 130 x 106..140, medium: 310 x the same.)
//   Text, Figure, Glyph     a text (Tone.Small, Normal, Large), a large number, a sign. Even(text): digits of one width, for numbers.
//   Rows, Row, Line         lines under each other; a line with title, text under it, a mark before and a word at its end.
//   Press                   makes anything something one can press: a plate under the pointer, an answer to the press, its name.
//   Round, Chip             a round button with a sign; a button with a sign and a word.
//   Empty                   what a card says when there is nothing, with a button if something can be done.
//   Titled, Called, Bleeds  shows its name everywhere; its name when it is not the kind's; fills the card up to its edges.
//   Aside(text), Name(text) a short word in the card's title or foot: a count, "3 of 5"; another name than the one it began with.
//   Change(action)          put new content in: a tile of 8.1 slides, other cards fade. Only for news, never for a clock.
//   OnlyWhenSeen            true: not asked for anything while a window covers it (readings, and everything that costs work).
//   Sample                  true in the gallery and the tests: pretend readings, nothing is asked from the system or the network.
// Drawn parts: WidgetRing (a share of something), WidgetBar, WidgetGraph (the last readings), WidgetDial, WidgetMonth, WidgetSky,
// WidgetPlate (a loose piece of Windows 7's glass). Each takes Tone and draws itself for its style.
internal abstract class WidgetView
{
	internal WidgetItem Item = new WidgetItem();

	// The tone of this one card (WidgetTone.For).
	internal WidgetTone Tone = WidgetTone.Dark;

	internal WidgetWindow? Owner;

	internal Action? Changed;

	internal bool Sample;

	internal Size Room = new Size(132.0, 132.0);

	internal WidgetStage? Stage;

	internal TextBlock? AsideText, NameText;

	protected string Size => Item.Size;

	// Shows its name on a Mac and in Windows 7 too. (Windows 11 and 8.1 always name a card.)
	internal virtual bool Titled => false;

	// Its name on the card, when it is not that of its kind (the assistant one has chosen).
	internal virtual string? Called => null;

	// Fills the whole card, up to its edges. (In Windows 11 it is a picture under the title, in Windows 7 one in a frame of glass.)
	internal virtual bool Bleeds => false;

	internal virtual bool OnlyWhenSeen => false;

	// In front of the windows for a moment, as long as no game or film fills the screen (after a change: Owner.Order()).
	internal virtual bool Forward => false;

	// How far from the right edge the cross that closes the card stands, in the middle of its height; null: in the corner.
	internal virtual double? CrossAt => null;

	internal virtual bool Closable => true;

	internal abstract FrameworkElement Build();

	internal virtual void Refresh()
	{
	}

	// The moment of the next refresh.
	internal virtual long Next(long now) => long.MaxValue;

	internal virtual void Menu(ContextMenu m)
	{
	}

	// Something can be dropped on it (Takes says what).
	internal virtual bool Drops => false;

	internal virtual bool Takes(IDataObject data) => false;

	internal virtual void Take(IDataObject data)
	{
	}

	internal virtual void Dispose()
	{
	}

	protected static long NextMinute(long now)
	{
		DateTime t = DateTime.Now;
		return now + 60000 - (t.Second * 1000 + t.Millisecond) + 20;
	}

	protected static CultureInfo Local => CultureInfo.CurrentCulture;

	protected static string Cap(string s) => s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s.Substring(1);

	// ----- text

	protected TextBlock Text(string text, double size, Brush? ink = null, FontWeight? weight = null, HorizontalAlignment at = HorizontalAlignment.Left) => new TextBlock
	{
		Text = text,
		FontFamily = Tone.Words,
		FontSize = size,
		FontWeight = weight ?? FontWeights.Normal,
		Foreground = ink ?? Tone.Ink,
		TextTrimming = TextTrimming.CharacterEllipsis,
		HorizontalAlignment = at,
		TextAlignment = at == HorizontalAlignment.Center ? TextAlignment.Center : TextAlignment.Left
	};

	// On as many lines as fit: for sentences.
	protected TextBlock Sentence(string text, double size, Brush? ink = null, HorizontalAlignment at = HorizontalAlignment.Center)
	{
		TextBlock t = Text(text, size, ink ?? Tone.Ink2, at: at);
		t.TextWrapping = TextWrapping.Wrap;
		return t;
	}

	// A large number: thin in 8.1, upright and quiet elsewhere. Its line is as high as the number, so it can be placed exactly.
	protected TextBlock Figure(string text, double size, HorizontalAlignment at = HorizontalAlignment.Left)
	{
		TextBlock t = Text(text, size, Tone.Ink, Tone.Tiles || size > 46.0 || Tone.Seven ? FontWeights.Normal : Tone.Eleven ? FontWeights.SemiBold : FontWeights.Medium, at);
		t.FontFamily = Tone.Figures;
		t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
		t.LineHeight = Math.Round(size * 1.06);
		t.TextTrimming = TextTrimming.None;
		return Even(t);
	}

	// Digits of one width: for numbers that change or stand under each other.
	internal static TextBlock Even(TextBlock t)
	{
		Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
		return t;
	}

	protected TextBlock Glyph(int glyph, double size, Brush? ink = null) => new TextBlock
	{
		Text = ((char)glyph).ToString(),
		FontFamily = Tone.Symbols,
		FontSize = size,
		Foreground = ink ?? Tone.Sign,
		HorizontalAlignment = HorizontalAlignment.Center,
		VerticalAlignment = VerticalAlignment.Center
	};

	protected static T Put<T>(T part, double left = 0.0, double top = 0.0, double right = 0.0, double foot = 0.0, VerticalAlignment? down = null, HorizontalAlignment? across = null) where T : FrameworkElement
	{
		part.Margin = new Thickness(left, top, right, foot);
		part.VerticalAlignment = down ?? part.VerticalAlignment;
		part.HorizontalAlignment = across ?? part.HorizontalAlignment;
		return part;
	}

	protected static T To<T>(T part, Dock side) where T : FrameworkElement
	{
		DockPanel.SetDock(part, side);
		return part;
	}

	// A short word beside the name of the card.
	protected void Aside(string text)
	{
		if (AsideText != null && AsideText.Text != text)
		{
			AsideText.Text = text;
		}
	}

	// Another name on the card than the one it was built with (the place a map shows).
	protected void Name(string text)
	{
		if (NameText != null && NameText.Text != text)
		{
			NameText.Text = text;
		}
	}

	// ----- lines

	// Equal lines that fill the room; fewer lines than there is room for stay at the top, each as high as when it is full.
	protected UniformGrid Rows(IEnumerable<UIElement> rows, int room)
	{
		UniformGrid g = new UniformGrid { Columns = 1, Rows = room };
		foreach (UIElement r in rows.Take(room))
		{
			g.Children.Add(r);
		}
		return g;
	}

	// One line: what stands before it (a mark, a sign, a picture), its title, a text under that, and a word at the end.
	protected FrameworkElement Row(UIElement? mark, string title, string under = "", string end = "", bool strong = true)
	{
		DockPanel d = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
		if (mark is FrameworkElement m)
		{
			m.VerticalAlignment = VerticalAlignment.Center;
			m.Margin = new Thickness(0.0, 0.0, 10.0, 0.0);
			d.Children.Add(To(m, Dock.Left));
		}
		if (end.Length > 0)
		{
			d.Children.Add(To(Put(Even(Text(end, Tone.Small, Tone.Ink2)), 10.0, 0.0, down: VerticalAlignment.Center), Dock.Right));
		}
		StackPanel two = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		two.Children.Add(Text(title, Tone.Normal, weight: strong ? Strong : FontWeights.Normal));
		if (under.Length > 0)
		{
			two.Children.Add(Text(under, Tone.Small, Tone.Ink2));
		}
		d.Children.Add(two);
		return d;
	}

	// A name and its value, with a hairline above.
	protected FrameworkElement Fact(string name, TextBlock value, bool first = false)
	{
		DockPanel d = new DockPanel();
		Even(value);
		TextBlock n = Text(name, Tone.Normal, Tone.Ink2);
		n.VerticalAlignment = value.VerticalAlignment = VerticalAlignment.Center;
		value.HorizontalAlignment = HorizontalAlignment.Right;
		value.Margin = new Thickness(16.0, 0.0, 0.0, 0.0);
		d.Children.Add(To(n, Dock.Left));
		d.Children.Add(value);
		return first ? d : new Border { BorderBrush = Tone.Line, BorderThickness = new Thickness(0.0, 1.0, 0.0, 0.0), Child = d };
	}

	// The weight of titles. (8.1 keeps to one thin letter.)
	protected FontWeight Strong => Tone.Tiles ? FontWeights.Normal : FontWeights.SemiBold;

	protected FrameworkElement Dot(Brush? colour = null) => new System.Windows.Shapes.Ellipse { Width = 7.0, Height = 7.0, Fill = Tone.Tiles ? Tone.Ink : colour ?? Tone.Sign };

	// ----- what can be pressed

	internal FrameworkElement Press(UIElement inside, string name, Action click, double? round = null, Brush? back = null, bool tip = true)
	{
		Brush rest = back ?? Look.HitOnly;
		Border b = new Border { Background = rest, CornerRadius = new CornerRadius(Tone.Tiles ? 0.0 : round ?? Tone.Inner), Child = inside, ToolTip = tip ? name : null };
		AutomationProperties.SetName(b, name);
		bool down = false;
		b.MouseEnter += delegate { b.Background = Tone.Lift2; };
		b.MouseLeave += delegate
		{
			b.Background = rest;
			Sink(false);
		};
		b.MouseLeftButtonDown += delegate { Sink(true); };
		b.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
		{
			e.Handled = true;
			Sink(false);
			click();
		};
		return b;

		void Sink(bool on)
		{
			if (down == on)
			{
				return;
			}
			down = on;
			// (the whole tile of 8.1 answers by itself)
			if (b.Child != null && !Tone.Tiles)
			{
				b.Child.Opacity = on ? 0.62 : 1.0;
			}
		}
	}

	protected Button Round(int glyph, double size, string name, Action click, double font = 14.0, bool plain = false)
	{
		FrameworkElementFactory back = new FrameworkElementFactory(typeof(Border)) { Name = "back" };
		back.SetValue(Border.CornerRadiusProperty, new CornerRadius(Tone.Eleven ? Tone.Inner : size / 2.0));
		if (Tone.Tiles)
		{
			// (a thin ring, as 8.1 drew its round buttons)
			back.SetValue(Border.BorderBrushProperty, plain ? Brushes.Transparent : Tone.Ink);
			back.SetValue(Border.BorderThicknessProperty, new Thickness(plain ? 0.0 : 1.5));
		}
		else if (Tone.Seven && !plain)
		{
			back.SetValue(Border.BorderBrushProperty, Tone.Line);
			back.SetValue(Border.BorderThicknessProperty, new Thickness(1.0));
		}
		back.SetValue(Border.BackgroundProperty, plain || Tone.Tiles ? Look.HitOnly : Tone.Lift);
		FrameworkElementFactory inner = new FrameworkElementFactory(typeof(ContentPresenter)) { Name = "sign" };
		inner.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
		inner.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		back.AppendChild(inner);
		ControlTemplate t = new ControlTemplate(typeof(Button)) { VisualTree = back };
		Trigger over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
		over.Setters.Add(new Setter(Border.BackgroundProperty, Tone.Lift2, "back"));
		t.Triggers.Add(over);
		Trigger down = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
		down.Setters.Add(new Setter(UIElement.OpacityProperty, 0.55, "sign"));
		t.Triggers.Add(down);
		Button b = new Button { Width = size, Height = size, Focusable = false, Template = t, ToolTip = name, Content = Glyph(glyph, font, Tone.Ink) };
		AutomationProperties.SetName(b, name);
		b.Click += delegate { click(); };
		return b;
	}

	protected static void Show(Button b, int glyph, string name)
	{
		((TextBlock)b.Content).Text = ((char)glyph).ToString();
		b.ToolTip = name;
		AutomationProperties.SetName(b, name);
	}

	// A button with a sign and a word, beside each other or the word below.
	protected FrameworkElement Chip(int glyph, string word, string name, Action click, bool below = false)
	{
		StackPanel s = new StackPanel { Orientation = below ? Orientation.Vertical : Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		s.Children.Add(Glyph(glyph, below ? 18.0 : 13.0));
		s.Children.Add(Put(Text(word, Tone.Mac && !below ? 12.0 : Tone.Small + (below ? 0.0 : 1.0), at: HorizontalAlignment.Center), below ? 0.0 : 7.0, below ? 5.0 : 0.0, 0.0, 1.0, VerticalAlignment.Center));
		return Press(s, name, click, Tone.Mac ? below ? 12.0 : 16.0 : null, Tone.Lift, tip: below);
	}

	// ----- nothing to show

	protected FrameworkElement Empty(int glyph, string says, string more = "", string? button = null, Action? click = null)
	{
		bool small = Size == "S";
		StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		if (Size != "M" || button == null || more.Length == 0)   // (no room for all four on a medium card)
		{
			s.Children.Add(Glyph(glyph, small ? 22.0 : 24.0, button == null ? Tone.Ink2 : null));
		}
		TextBlock t = Sentence(says, small ? Tone.Small + 1.0 : Tone.Normal, button != null || more.Length > 0 ? Tone.Ink : Tone.Ink2);
		t.FontWeight = button != null || more.Length > 0 ? Strong : FontWeights.Normal;
		s.Children.Add(Put(t, 0.0, 7.0));
		if (more.Length > 0)
		{
			s.Children.Add(Put(Sentence(more, Tone.Small), 0.0, 2.0));
		}
		if (button != null && click != null)
		{
			TextBlock word = Text(button, Tone.Normal, Tone.Tiles ? Tone.Ink : Tone.Accent, Strong, HorizontalAlignment.Center);
			s.Children.Add(Put(Press(Put(word, 14.0, 4.0, 14.0, 5.0), button, click, Tone.Mac ? 14.0 : null, Tone.Lift, tip: false), 0.0, 8.0, across: HorizontalAlignment.Center));
		}
		return s;
	}

	// ----- news

	protected void Change(Action put)
	{
		if (Stage == null || Sample || Owner == null)
		{
			put();
			return;
		}
		Stage.Change(put, Tone.Tiles);
	}
}

// What stands around a card's content, as the style wants it.
internal static class WidgetFrame
{
	// Builds the view (its Item and Tone are set) and returns what goes into a WidgetCard.
	internal static FrameworkElement Around(WidgetView v, WidgetKind kind)
	{
		WidgetTone t = v.Tone;
		(double w, double h) = Widgets.SizeOf(v.Item.Size, kind);
		w -= WidgetCard.SpareFor(t);
		if (kind.Bar && v.Item.Size == "S")
		{
			v.Room = new Size(w, h);
			FrameworkElement line = v.Build();
			v.Refresh();
			return line;
		}
		bool whole = v.Bleeds && (t.Mac || t.Tiles) || t.Shape is WidgetShape.Dial or WidgetShape.Gauges or WidgetShape.Page;
		bool row = t.Eleven, foot = t.Tiles, head = (t.Mac || t.Seven) && v.Titled && !whole;
		double e = t.Shape == WidgetShape.Frame ? WidgetCard.FrameWide : v.Bleeds && t.Seven ? 7.0 : t.Edge;
		Thickness pad = whole ? default : row ? new Thickness(e, 40.0, e, e) : foot ? new Thickness(e, e, e, 32.0) : new Thickness(e, t.Shape == WidgetShape.Note ? 20.0 : e, e, e);
		if (head)
		{
			pad.Top += t.Shape == WidgetShape.Note ? 26.0 : t.Mac ? 24.0 : 26.0;
		}
		v.Room = new Size(Math.Max(8.0, w - pad.Left - pad.Right), Math.Max(8.0, h - pad.Top - pad.Bottom));
		v.AsideText = v.NameText = null;
		Grid all = new Grid();
		FrameworkElement? name = null;
		if (row)
		{
			name = TitleRow(v, kind);
		}
		else if (foot)
		{
			name = Foot(v, kind, v.Bleeds);
		}
		else if (head)
		{
			name = Head(v, kind, pad);
		}
		FrameworkElement body = v.Build();
		WidgetStage stage = v.Stage = new WidgetStage { Margin = pad };
		stage.Children.Add(body);
		v.Refresh();
		all.Children.Add(stage);
		if (v.Bleeds && t.Mac && !t.Contrast)
		{
			all.Children.Add(new WidgetRim(t));
		}
		if (name != null)
		{
			all.Children.Add(name);
		}
		return all;
	}

	private static TextBlock Words(WidgetTone t, string text, double size, Brush ink, FontWeight weight) => new TextBlock { Text = text, FontFamily = t.Words, FontSize = size, Foreground = ink, FontWeight = weight, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

	private static TextBlock Sign(WidgetTone t, int glyph, double size) => new TextBlock { Text = ((char)glyph).ToString(), FontFamily = t.Symbols, FontSize = size, Foreground = t.Sign, VerticalAlignment = VerticalAlignment.Center };

	// Windows 11: a sign, the name, what there is to say beside it, and "..." for the menu.
	private static FrameworkElement TitleRow(WidgetView v, WidgetKind kind)
	{
		WidgetTone t = v.Tone;
		DockPanel d = new DockPanel { Height = 24.0, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(t.Edge, 8.0, 6.0, 0.0) };
		TextBlock sign = Sign(t, kind.Glyph, 14.0);
		sign.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
		DockPanel.SetDock(sign, Dock.Left);
		d.Children.Add(sign);
		FrameworkElement more = v.Press(new TextBlock { Text = "\uE712", FontFamily = t.Symbols, FontSize = 14.0, Foreground = t.Ink2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, kind.Name + ": more options", delegate { v.Owner?.OpenMenu(); });
		(more.Width, more.Height) = (28.0, 24.0);
		DockPanel.SetDock(more, Dock.Right);
		d.Children.Add(more);
		TextBlock aside = v.AsideText = Words(t, "", t.Small, t.Ink2, FontWeights.Normal);
		aside.Margin = new Thickness(8.0, 0.0, 4.0, 0.0);
		DockPanel.SetDock(aside, Dock.Right);
		d.Children.Add(aside);
		d.Children.Add(v.NameText = Words(t, v.Called ?? kind.Name, t.Head, t.Ink, FontWeights.Normal));
		return d;
	}

	// Windows 8.1: the name small at the bottom left, a count at the right.
	private static FrameworkElement Foot(WidgetView v, WidgetKind kind, bool shade)
	{
		WidgetTone t = v.Tone;
		DockPanel d = new DockPanel { Height = 30.0, Margin = new Thickness(t.Edge, 0.0, t.Edge, 1.0) };
		TextBlock aside = v.AsideText = Words(t, "", 13.0, t.Ink, FontWeights.SemiBold);
		DockPanel.SetDock(aside, Dock.Right);
		aside.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		d.Children.Add(aside);
		d.Children.Add(v.NameText = Words(t, v.Called ?? kind.Name, t.Head, t.Ink, FontWeights.Normal));
		return new Border { VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Child = d, Background = shade ? Shade : null };
	}

	private static readonly Brush Shade = WidgetTone.Fall((0x00000000, 0.0), (0x70000000, 0.55), (unchecked((int)0x90000000), 1.0));

	// A Mac and Windows 7: the name of a card that needs one, in the card's own colour.
	private static FrameworkElement Head(WidgetView v, WidgetKind kind, Thickness pad)
	{
		WidgetTone t = v.Tone;
		bool note = t.Shape == WidgetShape.Note;
		DockPanel d = new DockPanel { Height = 20.0, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(pad.Left, note ? 16.0 : t.Edge - 3.0, pad.Right, 0.0) };
		if (t.Seven && !note)
		{
			TextBlock sign = Sign(t, kind.Glyph, 13.0);
			sign.Margin = new Thickness(0.0, 0.0, 7.0, 0.0);
			DockPanel.SetDock(sign, Dock.Left);
			d.Children.Add(sign);
		}
		TextBlock aside = v.AsideText = Words(t, "", t.Mac ? 12.0 : t.Small, t.Ink2, FontWeights.Normal);
		DockPanel.SetDock(aside, Dock.Right);
		aside.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		d.Children.Add(aside);
		d.Children.Add(v.NameText = Words(t, v.Called ?? kind.Name, t.Head, t.Mac || note ? t.Sign : t.Ink, FontWeights.SemiBold));
		return d;
	}
}

// Where the content of a card stands. When it changes for news, the old one is kept as a picture for a quarter of a second and goes
// up and away while the new one follows (8.1), or the new one fades in. Afterwards nothing of it is left.
internal sealed class WidgetStage : Grid
{
	private Image? _old;

	internal static int Moves;   // for the tests

	internal void Change(Action put, bool slides)
	{
		if (!Motion.Enabled || !IsVisible || ActualHeight < 8.0 || Children.Count == 0)
		{
			put();
			return;
		}
		FrameworkElement body = (FrameworkElement)Children[0];
		Moves++;
		if (!slides || Motion.Still)
		{
			put();
			body.BeginAnimation(OpacityProperty, Motion.Anim(0.0, 1.0, Motion.Tok.FadeOutLong));
			return;
		}
		Over();
		double k = VisualTreeHelper.GetDpi(this).DpiScaleX, high = ActualHeight;
		RenderTargetBitmap shot = new RenderTargetBitmap(Math.Max(1, (int)(ActualWidth * k)), Math.Max(1, (int)(high * k)), 96.0 * k, 96.0 * k, PixelFormats.Pbgra32);
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(new VisualBrush(this) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0.0, 0.0, ActualWidth, high) }, null, new Rect(0.0, 0.0, ActualWidth, high));
		}
		shot.Render(v);
		put();
		ClipToBounds = true;
		_old = new Image { Source = shot, Stretch = Stretch.Fill, IsHitTestVisible = false, RenderTransform = new TranslateTransform(0.0, -high) };
		Children.Add(_old);
		TranslateTransform come = new TranslateTransform();
		body.RenderTransform = come;
		DoubleAnimation into = Motion.Anim(high, 0.0, Motion.Tok.MovePanel);
		Image mine = _old;
		into.Completed += delegate
		{
			if (_old == mine)
			{
				Over();
			}
		};
		_old.RenderTransform.BeginAnimation(TranslateTransform.YProperty, Motion.Anim(0.0, -high, Motion.Tok.MovePanel));
		come.BeginAnimation(TranslateTransform.YProperty, into);
	}

	private void Over()
	{
		if (_old != null)
		{
			_old.Source = null;
			Children.Remove(_old);
			_old = null;
		}
		if (Children.Count > 0)
		{
			((FrameworkElement)Children[0]).RenderTransform = null;
		}
		ClipToBounds = false;
	}
}
