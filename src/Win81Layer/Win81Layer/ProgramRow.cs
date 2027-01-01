#nullable enable

using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// The list of the first page. Its rows draw themselves: a row made of elements, bindings and templates took 3 ms, and twenty
// of them were half the time the window needed to open.
internal sealed class ProgramList : ListBox
{
	internal HubPalette Pal = null!;

	internal bool Io = true;   // with what each reads and writes

	internal System.Collections.Generic.IEnumerable<ProgramRow> Rows()
	{
		for (int i = 0; i < Items.Count; i++)
		{
			if (ItemContainerGenerator.ContainerFromIndex(i) is ProgramRow r)
			{
				yield return r;
			}
		}
	}

	protected override DependencyObject GetContainerForItemOverride() => new ProgramRow(this);

	protected override bool IsItemItsOwnContainerOverride(object item) => false;
}

// One program, or one process of an opened program. The two buttons in it are real ones, for the mouse and for screen readers,
// and are made when the row is pointed at or chosen.
internal sealed class ProgramRow : ListBoxItem
{
	internal const double Right = 20.0;

	private double Numbers => 84.0 + 80.0 + (_list.Io ? 92.0 : 0.0) + 78.0;

	private readonly ProgramList _list;

	private readonly VisualCollection _parts;

	private Button? _arrow, _end;

	private ActivityRow? _row;

	private readonly (string Text, double Room, OneLine Drawn)[] _texts = new (string, double, OneLine)[5];

	private static readonly Typeface Face = new Typeface(ActivityWindow.Ui, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Sign = new Typeface(ActivityWindow.Glyphs, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

	private static OneLine? _turn;

	private static (Brush, double) _turnOf;

	internal ProgramRow(ProgramList list)
	{
		_list = list;
		_parts = new VisualCollection(this);
		OverridesDefaultStyle = true;
		FocusVisualStyle = null;
		RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
	}

	protected override int VisualChildrenCount => _parts.Count;

	protected override Visual GetVisualChild(int index) => _parts[index];

	protected override void OnContentChanged(object oldContent, object newContent)
	{
		if (_row != null)
		{
			_row.PropertyChanged -= Changed;
		}
		_row = newContent as ActivityRow;
		Focusable = IsHitTestVisible = _row?.Heading != true;
		if (_row != null)
		{
			_row.PropertyChanged += Changed;
		}
		Buttons();
		InvalidateMeasure();
		InvalidateVisual();
	}

	private void Changed(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName is nameof(ActivityRow.End) or nameof(ActivityRow.CanEnd) or nameof(ActivityRow.Many))
		{
			Buttons();
		}
		if (e.PropertyName is not (nameof(ActivityRow.End) or nameof(ActivityRow.CanEnd)))
		{
			InvalidateVisual();
		}
	}

	// ---- the buttons

	private bool Pointed => (IsMouseOver || IsSelected) && _row?.Heading != true;

	private void Buttons()
	{
		bool arrow = _row?.Many == Visibility.Visible && Pointed, end = _row is { CanEnd: true } && Pointed;
		if (arrow && _arrow == null)
		{
			_arrow = new Button { Name = "Arrow", Focusable = false, Template = Nothing };
			AutomationProperties.SetName(_arrow, "Show its processes");
			_arrow.MouseEnter += delegate { InvalidateVisual(); };
			_arrow.MouseLeave += delegate { InvalidateVisual(); };
			_parts.Add(_arrow);
			InvalidateMeasure();
		}
		if (end && _end == null)
		{
			_end = new Button { Name = "EndIt", Focusable = false, Template = Framed, FontSize = 12.0, Foreground = _list.Pal.Ink, Background = _list.Pal.Card, BorderBrush = _list.Pal.CardBorder, BorderThickness = new Thickness(1.0) };
			_parts.Add(_end);
			InvalidateMeasure();
		}
		if (_arrow != null)
		{
			_arrow.Visibility = arrow ? Visibility.Visible : Visibility.Collapsed;
		}
		if (_end != null)
		{
			_end.Visibility = end ? Visibility.Visible : Visibility.Collapsed;
			_end.Content = _row?.End;
		}
	}

	private static ControlTemplate? _nothing, _framed;

	private static bool _framedRound;

	// Only a place to press: the row draws the sign and what is behind it.
	private static ControlTemplate Nothing
	{
		get
		{
			if (_nothing == null)
			{
				FrameworkElementFactory b = new FrameworkElementFactory(typeof(Border));
				b.SetValue(Border.BackgroundProperty, Brushes.Transparent);
				_nothing = new ControlTemplate(typeof(Button)) { VisualTree = b };
				_nothing.Seal();
			}
			return _nothing;
		}
	}

	private static ControlTemplate Framed
	{
		get
		{
			if (_framed == null || _framedRound != Look.Premium)
			{
				_framedRound = Look.Premium;
				FrameworkElementFactory b = new FrameworkElementFactory(typeof(Border), "B"), c = new FrameworkElementFactory(typeof(ContentPresenter));
				b.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
				b.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
				b.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
				b.SetValue(Border.CornerRadiusProperty, new CornerRadius(_framedRound ? 6.0 : 0.0));
				c.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
				c.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
				b.AppendChild(c);
				Trigger over = new Trigger { Property = IsMouseOverProperty, Value = true };
				over.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Act.Selected"), "B"));
				_framed = new ControlTemplate(typeof(Button)) { VisualTree = b };
				_framed.Triggers.Add(over);
				_framed.Seal();
			}
			return _framed;
		}
	}

	protected override void OnMouseEnter(MouseEventArgs e)
	{
		base.OnMouseEnter(e);
		Buttons();
		InvalidateVisual();
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		Buttons();
		InvalidateVisual();
	}

	protected override void OnSelected(RoutedEventArgs e)
	{
		base.OnSelected(e);
		Buttons();
		InvalidateVisual();
	}

	protected override void OnUnselected(RoutedEventArgs e)
	{
		base.OnUnselected(e);
		Buttons();
		InvalidateVisual();
	}

	// ---- where things are

	private double Start => 8.0 + (_row?.Child == true ? 26.0 : 0.0);

	private double Tall => _row?.Height ?? 40.0;

	protected override Size MeasureOverride(Size room)
	{
		_arrow?.Measure(new Size(18.0, 24.0));
		_end?.Measure(new Size(66.0, 24.0));
		return new Size(0.0, Tall);   // (as wide as the list is; asking for a width would keep it after the window got narrower)
	}

	protected override Size ArrangeOverride(Size size)
	{
		double top = (size.Height - 24.0) / 2.0;
		_arrow?.Arrange(new Rect(Start, top, 18.0, 24.0));
		_end?.Arrange(new Rect(Math.Max(0.0, size.Width - Right - 66.0), top, 66.0, 24.0));
		return size;
	}

	// ---- drawing

	private OneLine Words(int slot, string text, double size, Brush ink, double room)
	{
		ref (string Text, double Room, OneLine Drawn) had = ref _texts[slot];
		if (had.Drawn == null || had.Text != text || had.Room != room)
		{
			had = (text, room, new OneLine(text, Face, size, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip, room));
		}
		return had.Drawn;
	}

	protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
	{
		Array.Clear(_texts);
		_turn = null;
		InvalidateVisual();
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight;
		HubPalette pal = _list.Pal;
		double round = Look.Premium ? 8.0 : 0.0;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));   // the mouse finds the whole row
		if (Pointed)
		{
			dc.DrawRoundedRectangle(IsSelected ? pal.Pressed : pal.RowHover, null, new Rect(0.0, 0.0, Math.Max(0.0, w - 12.0), h), round, round);
		}
		if (_row is not ActivityRow r)
		{
			return;
		}
		if (r.Heading)
		{
			OneLine title = Words(0, r.Name, 12.5, pal.Ink2, Math.Max(8.0, w - 80.0));
			double line = Math.Round(h - 7.0 - title.Height);
			title.Draw(dc, 8.0, line);
			if (r.Note.Length > 0)
			{
				Words(1, r.Note, 12.5, pal.Ink2, 0.0).Draw(dc, Math.Round(8.0 + title.Width + 8.0), line);
			}
			return;
		}
		double x = Start;
		if (r.Many == Visibility.Visible)
		{
			if (_arrow is { IsMouseOver: true })
			{
				dc.DrawRoundedRectangle(pal.Pressed, null, new Rect(x, (h - 24.0) / 2.0, 18.0, 24.0), Look.Premium ? 6.0 : 0.0, Look.Premium ? 6.0 : 0.0);
			}
			double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
			if (_turn == null || _turnOf != (pal.Ink2, dpi))
			{
				_turnOf = (pal.Ink2, dpi);
				_turn = new OneLine("\uE76C", Sign, 9.0, pal.Ink2, dpi);
			}
			Point middle = new Point(x + 9.0, h / 2.0);
			if (r.Open)
			{
				dc.PushTransform(new RotateTransform(90.0, middle.X, middle.Y));
			}
			_turn.Draw(dc, Math.Round(middle.X - _turn.Width / 2.0), Math.Round(middle.Y - _turn.Height / 2.0));
			if (r.Open)
			{
				dc.Pop();
			}
		}
		x += _list.Io ? 22.0 : 0.0;   // (no arrow when a program is one line)
		if (r.Icon != null)
		{
			dc.DrawImage(r.Icon, new Rect(x, (h - 20.0) / 2.0, 20.0, 20.0));
		}
		x += 30.0;
		double numbers = Math.Max(x, w - Right - Numbers);
		double names = Math.Max(8.0, numbers - x);
		OneLine name = Words(0, r.Name, 13.5, pal.Ink, names);
		OneLine? note = r.Note.Length > 0 ? Words(1, r.Note, 11.5, pal.Ink2, names) : null;
		double top = Math.Round((h - name.Height - (note?.Height ?? 0.0)) / 2.0);
		name.Draw(dc, x, top);
		if (note != null)
		{
			note.Draw(dc, x, Math.Round(top + name.Height));
		}
		double edge = w - Right - Numbers;
		int slot = 2;
		foreach ((string text, double room) in new[] { (r.Mem, 84.0), (r.Cpu, 80.0), (_list.Io ? r.Io : "", 92.0) })
		{
			edge += room;
			if (text.Length > 0)
			{
				OneLine t = Words(slot, text, 13.5, pal.Ink, 0.0);
				t.Draw(dc, Math.Round(edge - t.Width), Math.Round((h - t.Height) / 2.0));
			}
			slot++;
		}
	}
}
