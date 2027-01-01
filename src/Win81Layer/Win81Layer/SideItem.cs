#nullable enable

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Win81Layer;

// A page of PC settings at the left side: its sign and its name. A list item like any other to the keyboard and to screen
// readers, that draws itself: two dozen of them made of elements were a fifth of the window's opening.
internal sealed class SideItem : ListBoxItem
{
	private static readonly Typeface Face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Strong = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), Signs = new Typeface(PcSettingsWindow.Glyphs, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

	// how far the wash under the pointer has come in
	private static readonly DependencyProperty GlowProperty = DependencyProperty.Register("Glow", typeof(double), typeof(SideItem), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

	private readonly HubPalette _pal;

	private readonly StyleKind _kind = ShellStyle.Now;

	private readonly string _tile, _sign;

	private string _word;

	private OneLine? _signDrawn, _wordDrawn;

	private double _wordRoom;

	private bool _drawnOn;

	internal SideItem(HubPalette pal, string tile, char sign, string word)
	{
		(_pal, _tile, _sign, _word) = (pal, tile, sign.ToString(), word);
		OverridesDefaultStyle = true;
		Style = null;   // (the shell's own style for list items would put its rows over the drawing)
		Height = Look.Premium ? 30.0 : _kind == StyleKind.Windows81 ? 32.0 : 26.0;
	}

	internal string Word
	{
		get => _word;
		set
		{
			if (_word != value)
			{
				_word = value;
				Again();
			}
		}
	}

	private void Again()
	{
		_signDrawn = _wordDrawn = null;
		InvalidateVisual();
	}

	protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
	{
		base.OnDpiChanged(oldDpi, newDpi);
		Again();
	}

	protected override void OnMouseEnter(MouseEventArgs e)
	{
		base.OnMouseEnter(e);
		BeginAnimation(GlowProperty, new DoubleAnimation(1.0, Motion.Dur(Motion.Cat.Hover)));
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		BeginAnimation(GlowProperty, new DoubleAnimation(0.0, Motion.Dur(Motion.Cat.Hover)));
	}

	protected override void OnSelected(RoutedEventArgs e)
	{
		base.OnSelected(e);
		InvalidateVisual();
	}

	protected override void OnUnselected(RoutedEventArgs e)
	{
		base.OnUnselected(e);
		InvalidateVisual();
	}

	protected override void OnRender(DrawingContext dc)
	{
		bool premium = Look.Premium, on = IsSelected;
		double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, glow = (double)GetValue(GlowProperty);
		double inset = premium ? 8.0 : 0.0, indent = premium ? 10.0 : 0.0, round = Look.RowRadius.TopLeft;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));   // (the pointer finds all of it)
		Rect wash = premium ? new Rect(8.0, 1.0, Math.Max(0.0, w - 16.0), Math.Max(0.0, h - 2.0)) : new Rect(0.0, 0.0, w, h);
		if (glow > 0.0)
		{
			dc.PushOpacity(glow);
			dc.DrawRoundedRectangle(_pal.Hover, null, wash, round, round);
			dc.Pop();
		}
		if (on)
		{
			dc.DrawRoundedRectangle(_pal.Selected, null, wash, round, round);
			if (_pal.SelectedBar != null)
			{
				Rect bar = premium ? new Rect(inset, Math.Round((h - 16.0) / 2.0), 3.0, 16.0) : new Rect(0.0, 0.0, 2.0, h);
				dc.DrawRoundedRectangle(_pal.SelectedBar, null, bar, premium ? 1.5 : 0.0, premium ? 1.5 : 0.0);
			}
		}
		if (_drawnOn != on)
		{
			_drawnOn = on;
			_signDrawn = _wordDrawn = null;
		}
		Brush ink = _pal.HighContrast && on ? SystemColors.HighlightTextBrush : on ? _pal.SelectedInk ?? _pal.RailInk : _pal.RailInk;
		if (!premium && !_pal.HighContrast)
		{
			// Windows 8.1 and Windows 7 list their pages by name alone
			double at = _kind == StyleKind.Windows81 ? 20.0 : 16.0, most = Math.Max(8.0, w - at - 8.0);
			if (_wordDrawn == null || _wordRoom != most)
			{
				_wordRoom = most;
				_wordDrawn = new OneLine(_word, on && _kind == StyleKind.Windows7 ? Strong : Face, _kind == StyleKind.Windows81 ? 14.5 : 12.5, ink, dpi, most);
			}
			_wordDrawn.Draw(dc, at, Math.Round((h - _wordDrawn.Height) / 2.0));
			return;
		}
		Rect tile = new Rect(8.0 + indent, Math.Round((h - 20.0) / 2.0), 20.0, 20.0);
		if (!_pal.QuietRail)
		{
			double corner = premium ? 6.0 : 0.0;
			if (_pal.HighContrast)
			{
				dc.DrawRoundedRectangle(_pal.MiniTile(_tile), new Pen(SystemColors.WindowTextBrush, 1.0), new Rect(tile.X + 0.5, tile.Y + 0.5, 19.0, 19.0), corner, corner);
			}
			else
			{
				dc.DrawRoundedRectangle(_pal.MiniTile(_tile), null, tile, corner, corner);
			}
		}
		// one accent for every page says nothing: on a quiet rail the plain symbol, in the entry's own ink
		_signDrawn ??= new OneLine(_sign, Signs, _pal.QuietRail ? 16.0 : 13.0, _pal.QuietRail ? ink : _pal.MiniGlyph, dpi);
		_signDrawn.Draw(dc, Math.Round(tile.X + (20.0 - _signDrawn.Width) / 2.0), Math.Round(tile.Y + (20.0 - _signDrawn.Height) / 2.0));
		double left = premium ? 48.0 : 36.0, room = Math.Max(8.0, w - left - 8.0 - inset);
		if (_wordDrawn == null || _wordRoom != room)
		{
			_wordRoom = room;
			_wordDrawn = new OneLine(_word, Face, 13.5, ink, dpi, room);
		}
		_wordDrawn.Draw(dc, left, Math.Round((h - _wordDrawn.Height) / 2.0));
	}
}

// The rows of a page, one below the other. While the window opens only those that fit it are laid out; the rest follows in a
// few small steps right after the first picture.
internal sealed class PageColumn : StackPanel
{
	private double _room = double.PositiveInfinity;

	private int _laid;

	// Before the page is shown: this much of it is enough for now.
	internal void Only(double room) => (_room, _steps) = (room, 0);

	internal bool Whole => double.IsInfinity(_room);

	private int _steps;

	// One more step; false when there is nothing left. A page that is no longer in a window is not laid out, so it would never be
	// done: it gets all its room for the next time. No page needs more than 80 steps.
	internal bool More(double step)
	{
		if (Whole)
		{
			return false;
		}
		_room = _laid >= InternalChildren.Count || ++_steps > 80 || PresentationSource.FromVisual(this) == null ? double.PositiveInfinity : _room + step;
		InvalidateMeasure();
		return !Whole;
	}

	internal void All()
	{
		if (!Whole)
		{
			_room = double.PositiveInfinity;
			InvalidateMeasure();
		}
	}

	protected override Size MeasureOverride(Size available)
	{
		if (Whole)
		{
			_laid = InternalChildren.Count;
			return base.MeasureOverride(available);
		}
		double w = 0.0, h = 0.0;
		_laid = 0;
		foreach (UIElement e in InternalChildren)
		{
			if (h > _room)
			{
				break;
			}
			e.Measure(new Size(available.Width, double.PositiveInfinity));
			w = Math.Max(w, e.DesiredSize.Width);
			h += e.DesiredSize.Height;
			_laid++;
		}
		return new Size(w, h);
	}

	protected override Size ArrangeOverride(Size size)
	{
		if (Whole)
		{
			return base.ArrangeOverride(size);
		}
		double y = 0.0;
		for (int i = 0; i < _laid; i++)
		{
			UIElement e = InternalChildren[i];
			e.Arrange(new Rect(0.0, y, Math.Max(size.Width, e.DesiredSize.Width), e.DesiredSize.Height));
			y += e.DesiredSize.Height;
		}
		return size;
	}
}
