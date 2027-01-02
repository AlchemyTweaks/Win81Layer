#nullable enable

using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Screen = System.Windows.Forms.Screen;

namespace Win81Layer;

// How many notifications wait, beside the clock; while it is quiet a moon stands there instead. With nothing to say it takes no room.
// It listens only while it is in a bar, and does nothing at rest. Every bar has its own.
internal sealed class NoticesBadge : Button
{
	private readonly Func<Screen?> _screen;

	private string _word = "";

	private bool _moon;

	private NoticesLook? _look;

	internal NoticesBadge(Func<Screen?> screen)
	{
		_screen = screen;
		(OverridesDefaultStyle, Style, FocusVisualStyle, Focusable, SnapsToDevicePixels) = (true, null, null, false, true);
		Visibility = Visibility.Collapsed;
		SetResourceReference(ForegroundProperty, "TB.GlyphInk");
		Click += delegate { Notices.Screen.ToggleList(_screen()); };
		Loaded += delegate { Notices.Changed -= Follow; Notices.Changed += Follow; Follow(); };
		Unloaded += delegate { Notices.Changed -= Follow; };
	}

	internal string QaWord => _moon ? "moon" : _word;

	internal void Follow()
	{
		NoticeQuiet quiet = Notices.Engine.Quiet;
		NoticeCount count = Notices.Engine.Count;
		bool on = Notices.Ours && SettingsStore.FastSnapshot.NoticesCount, moon = on && quiet.Why is (NoticeHold.Quiet or NoticeHold.Hours);   // (a focus mode has its own sign in the bar)
		string word = on && !moon && count.All > 0 ? NoticesWords.Count(count.All) : "";
		string said = count.All == 0 ? "" : (count.All == 1 ? "1 new notification" : count.All + " new notifications") + (count.By.Count > 0 ? ": " + string.Join(", ", count.By.OrderByDescending(static s => s.Count).Take(4).Select(static s => NoticesWords.Clean(s.Name) + " " + s.Count)) : "");
		string tip = (moon ? NoticesList.QuietWords(quiet) + (said.Length > 0 ? ". " + said : "") : said) + " (Win+N)";
		if (!Equals(ToolTip, tip))
		{
			ToolTip = tip;
			AutomationProperties.SetName(this, tip.Replace(" (Win+N)", ""));
		}
		if (word == _word && moon == _moon)
		{
			return;
		}
		bool came = _word.Length == 0 && !_moon;
		(_word, _moon, _look) = (word, moon, null);
		Visibility = word.Length > 0 || moon ? Visibility.Visible : Visibility.Collapsed;
		InvalidateMeasure();
		InvalidateVisual();
		if (came && IsVisible && Motion.Enabled)
		{
			DoubleAnimation fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(120.0)) { FillBehavior = FillBehavior.Stop };
			BeginAnimation(OpacityProperty, fade);
		}
	}

	// (as the cards in the list: on a tile of 8.1 the number is white, here it stands on the bar)
	private NoticesLook L => _look ??= new NoticesLook(ShellStyle.Now, false, list: true);

	private OneLine Line => new OneLine(_word, L.Strong, 10.5, L.CountInk, 1.0);

	private double Pill => _moon ? 16.0 : Math.Max(16.0, Math.Ceiling(Line.Width) + 10.0);

	protected override Size MeasureOverride(Size available) => new Size(Pill + 8.0, 20.0);

	protected override Size ArrangeOverride(Size at) => at;

	protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnPropertyChanged(e);
		if (e.Property == ForegroundProperty)
		{
			_look = null;   // (the bar has new colours, or another style)
			InvalidateVisual();
		}
		else if (e.Property == IsMouseOverProperty || e.Property == IsPressedProperty)
		{
			InvalidateVisual();
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));   // (the whole height of the bar can be hit)
		Point mid = new Point(Math.Round(w / 2.0), Math.Round(h / 2.0));
		if (_moon)
		{
			NoticesSigns.Draw(dc, NoticesSign.Moon, mid, Foreground ?? L.Ink, IsPressed ? 0.94 : 1.0);
			return;
		}
		double r = L.Metro || L.High ? 0.0 : 8.0, pill = Pill;
		Rect at = new Rect(Math.Round((w - pill) / 2.0), mid.Y - 8.0, pill, 16.0);
		dc.DrawRoundedRectangle(L.CountBack, null, at, r, r);
		if (IsMouseOver || IsPressed)
		{
			dc.DrawRoundedRectangle(IsPressed ? Down : Over, null, at, r, r);
		}
		OneLine l = Line;
		l.Draw(dc, at.X + (pill - l.Width) / 2.0, at.Y + (16.0 - l.Height) / 2.0);
	}

	private static readonly Brush Over = NoticesLook.Solid(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), Down = NoticesLook.Solid(Color.FromArgb(0x30, 0, 0, 0));
}
