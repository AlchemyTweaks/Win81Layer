#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// What there is to choose from.
// Bar: its small size is one line, as wide as a medium card.
internal sealed record WidgetKind(string Id, string Name, string About, int Glyph, string Sizes, Func<WidgetView> Make, bool Bar = false)
{
	internal static readonly WidgetKind[] All =
	{
		new WidgetKind("clock", "Clock", "The time, as a round clock or in large figures.", 0xE823, "SML", () => new ClockView()),
		new WidgetKind("calendar", "Calendar", "Today and the month. Turn the wheel over it for other months.", 0xE787, "SML", () => new CalendarView()),
		new WidgetKind("weather", "Weather", "Now and the days ahead, for your city or another one.", 0xE706, "SML", () => new WeatherView()),
		new WidgetKind("search", "Search", "Searches the web, or opens the address you type, in the browser you choose.", 0xE721, "SM", () => new SearchView(), Bar: true),
		new WidgetKind("claude", "Claude", "Write to Claude from the desktop: it opens as a new chat, in the browser you choose or in Claude's own app.", 0xE8BD, "SM", () => new AskView("claude"), Bar: true),
		new WidgetKind("chatgpt", "ChatGPT", "Write to ChatGPT, Gemini or Perplexity from the desktop. It opens as a new chat in the browser you choose.", 0xE8F2, "SM", () => new AskView("chatgpt"), Bar: true),
		new WidgetKind("drive", "Google Drive", "A new document, sheet or slides with one click, your latest files and the room that is left.", 0xE753, "SML", () => new DriveView()),
		new WidgetKind("sites", "Sites", "The sites you open every day. Drop a link on it to add one.", 0xE774, "SML", () => new SitesView()),
		new WidgetKind("focus", "Focus timer", "A stretch of work, then a short rest. 25 and 5 minutes, or longer.", 0xE916, "SML", () => new FocusTimerView()),
		new WidgetKind("music", "Now playing", "What is playing in any app, with its buttons.", 0xE8D6, "SML", () => new MusicView()),
		new WidgetKind("apps", "Apps", "The apps you use at this hour, or the ones you choose. Drop an app on it to add it.", 0xE71D, "SML", () => new AppsView()),
		new WidgetKind("system", "System", "Processor, memory and network.", 0xE9D9, "SML", () => new SystemView()),
		new WidgetKind("drives", "Drives", "How full each drive is. Click one to open it.", 0xEDA2, "SML", () => new DrivesView()),
		new WidgetKind("notes", "Notes", "A sheet to write on. It is saved as you type.", 0xE70B, "SML", () => new NotesView()),
		new WidgetKind("battery", "Batteries", "This laptop's battery and those of your wireless headphones, mouse and keyboard.", 0xE83F, "SML", () => new BatteryView()),
		new WidgetKind("world", "World clock", "The time in other cities.", 0xE909, "SML", () => new WorldView()),
		new WidgetKind("countdown", "Countdown", "The days left to New Year, to summer, or to a day of your own.", 0xEC92, "SML", () => new CountdownView()),
		new WidgetKind("photo", "Photo", "A picture of your own.", 0xE91B, "SML", () => new PhotoView()),
		new WidgetKind("github", "GitHub", "Reviews you are asked for, your issues and pull requests. Uses GitHub's own program (gh) if it is signed in, or a key of yours.", 0xE943, "SML", () => new GitHubView()),
		new WidgetKind("linear", "Linear", "The issues assigned to you, with a key of yours.", 0xE9D5, "SML", () => new LinearView()),
		new WidgetKind("slack", "Slack", "The latest messages Slack has told Windows about. No sign-in is needed.", 0xE8BD, "SML", () => new NewsView("slack")),
		new WidgetKind("news", "Notifications", "The latest from every app, or only from those you choose: chats, mail, reminders.", 0xEA8F, "SML", () => new NewsView()),
		new WidgetKind("map", "Map", "A place of your choice. The wheel brings it closer, a click opens the way there. The map comes from OpenStreetMap.", 0xE707, "SML", () => new MapView())
	};

	internal static WidgetKind? Find(string? id) => Array.Find(All, k => k.Id == id);

	internal string Fit(string? size) => size != null && size.Length == 1 && Sizes.Contains(size, StringComparison.Ordinal) ? size : Sizes.Contains('S') ? "S" : Sizes.Substring(0, 1);
}

// The content of one card. Built once for a size and the colours; Refresh puts what is new into it.
internal abstract class WidgetView
{
	internal WidgetItem Item = new WidgetItem();

	internal WidgetTone Tone = WidgetTone.Dark;

	internal WidgetWindow? Owner;

	internal Action? Changed;

	// The gallery and the tests: nothing is asked from the system or the network, pretended readings are shown.
	internal bool Sample;

	protected string Size => Item.Size;

	internal virtual bool OnlyWhenSeen => false;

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

	protected TextBlock Text(string text, double size, Brush? ink = null, FontWeight? weight = null, HorizontalAlignment at = HorizontalAlignment.Left)
	{
		return new TextBlock
		{
			Text = text,
			FontSize = size,
			FontWeight = weight ?? FontWeights.Normal,
			Foreground = ink ?? Tone.Ink,
			TextTrimming = TextTrimming.CharacterEllipsis,
			HorizontalAlignment = at,
			TextAlignment = at == HorizontalAlignment.Center ? TextAlignment.Center : TextAlignment.Left
		};
	}

	protected static readonly FontFamily Thin = new FontFamily("Segoe UI Light"), Semi = new FontFamily("Segoe UI Semilight"), Symbols = new FontFamily("Segoe MDL2 Assets");

	protected Button Round(int glyph, double size, string name, Action click, double font = 14.0, bool plain = false)
	{
		FrameworkElementFactory back = new FrameworkElementFactory(typeof(Border)) { Name = "back" };
		back.SetValue(Border.CornerRadiusProperty, new CornerRadius(size / 2.0));
		back.SetValue(Border.BackgroundProperty, plain ? Look.HitOnly : Tone.Lift);
		FrameworkElementFactory inner = new FrameworkElementFactory(typeof(ContentPresenter));
		inner.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
		inner.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		back.AppendChild(inner);
		ControlTemplate t = new ControlTemplate(typeof(Button)) { VisualTree = back };
		Trigger over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
		over.Setters.Add(new Setter(Border.BackgroundProperty, Tone.Lift2, "back"));
		t.Triggers.Add(over);
		Button b = new Button
		{
			Width = size,
			Height = size,
			Focusable = false,
			Template = t,
			ToolTip = name,
			Content = new TextBlock { Text = ((char)glyph).ToString(), FontFamily = Symbols, FontSize = font, Foreground = Tone.Ink }
		};
		System.Windows.Automation.AutomationProperties.SetName(b, name);
		b.Click += delegate { click(); };
		return b;
	}

	protected static void Glyph(Button b, int glyph) => ((TextBlock)b.Content).Text = ((char)glyph).ToString();
}

// ===== drawing parts

internal sealed class WidgetDial : FrameworkElement
{
	internal WidgetTone Tone = WidgetTone.Dark;

	internal DateTime Time;

	protected override void OnRender(DrawingContext dc)
	{
		double r = Math.Min(ActualWidth, ActualHeight) / 2.0;
		if (r < 10.0)
		{
			return;
		}
		Point c = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
		dc.DrawEllipse(Tone.Lift, null, c, r, r);
		double font = r * 0.225;
		Typeface face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
		for (int i = 1; i <= 60; i++)
		{
			double a = i * Math.PI / 30.0;
			bool hour = i % 5 == 0;
			Pen tick = new Pen(hour ? Tone.Ink : Tone.Ink2, hour ? Math.Max(1.2, r * 0.022) : Math.Max(0.7, r * 0.010));
			Vector d = new Vector(Math.Sin(a), -Math.Cos(a));
			dc.PushOpacity(hour ? 0.9 : 0.5);
			dc.DrawLine(tick, c + d * r * 0.95, c + d * r * (hour ? 0.88 : 0.91));
			dc.Pop();
			if (hour)
			{
				FormattedText t = new FormattedText((i / 5).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, font, Tone.Ink, 1.0);
				Point at = c + d * r * 0.72;
				dc.DrawText(t, new Point(at.X - t.Width / 2.0, at.Y - t.Height / 2.0));
			}
		}
		double min = Time.Minute / 60.0, hr = (Time.Hour % 12 + min) / 12.0;
		Hand(hr, 0.50, r * 0.075, Tone.Ink);
		Hand(min, 0.80, r * 0.055, Tone.Ink);
		dc.DrawEllipse(Tone.Accent, null, c, r * 0.055, r * 0.055);

		void Hand(double turn, double length, double thick, Brush ink)
		{
			double a = turn * 2.0 * Math.PI;
			Vector d = new Vector(Math.Sin(a), -Math.Cos(a));
			dc.DrawLine(new Pen(ink, thick * 0.45), c, c + d * r * 0.16);
			dc.DrawLine(new Pen(ink, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, c + d * r * 0.17, c + d * r * length);
			dc.DrawEllipse(ink, null, c, thick * 0.6, thick * 0.6);
		}
	}
}

// A ring that fills with a share, its number in the middle.
internal sealed class WidgetRing : FrameworkElement
{
	internal WidgetTone Tone = WidgetTone.Dark;

	internal string Label = "";

	internal string? Middle;

	// A share that is not a warning when it is nearly full.
	internal bool Calm;

	private double _share;

	internal double Share
	{
		get => _share;
		set
		{
			double v = double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.0;
			if (Math.Abs(v - _share) >= 0.004)
			{
				_share = v;
				InvalidateVisual();
			}
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		double side = Math.Min(ActualWidth, ActualHeight), thick = Math.Max(4.0, side * 0.095), r = side / 2.0 - thick / 2.0;
		if (r < 6.0)
		{
			return;
		}
		Point c = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
		dc.DrawEllipse(null, new Pen(Tone.Track, thick), c, r, r);
		Brush ink = _share >= 0.9 && !Calm ? Hot : Tone.Accent;
		if (_share >= 0.999)
		{
			dc.DrawEllipse(null, new Pen(ink, thick), c, r, r);
		}
		else if (_share > 0.001)
		{
			double a = _share * 2.0 * Math.PI;
			StreamGeometry g = new StreamGeometry();
			using (StreamGeometryContext s = g.Open())
			{
				s.BeginFigure(new Point(c.X, c.Y - r), false, false);
				s.ArcTo(new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new Size(r, r), 0.0, _share > 0.5, SweepDirection.Clockwise, true, true);
			}
			g.Freeze();
			dc.DrawGeometry(null, new Pen(ink, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
		}
		FormattedText n = Write(Middle ?? Math.Round(_share * 100.0).ToString("0", CultureInfo.InvariantCulture) + "%", side * 0.235, FontWeights.SemiBold, Tone.Ink);
		FormattedText l = Write(Label, Math.Max(9.5, side * 0.135), FontWeights.Normal, Tone.Ink2);
		double all = n.Height + l.Height - side * 0.03;
		dc.DrawText(n, new Point(c.X - n.Width / 2.0, c.Y - all / 2.0));
		dc.DrawText(l, new Point(c.X - l.Width / 2.0, c.Y + all / 2.0 - l.Height));
	}

	private static readonly Brush Hot = WidgetTone.B(Color.FromRgb(0xE0, 0x6C, 0x55));

	private static FormattedText Write(string text, double size, FontWeight weight, Brush ink) => new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), size, ink, 1.0);
}

internal sealed class WidgetMonth : FrameworkElement
{
	internal WidgetTone Tone = WidgetTone.Dark;

	internal DateTime Month = DateTime.Today;

	internal DateTime Today = DateTime.Today;

	internal double Font = 11.0;

	// The six weeks a month can touch, from the first day of the week it starts in.
	internal static DateTime FirstShown(DateTime month, DayOfWeek first)
	{
		DateTime d = new DateTime(month.Year, month.Month, 1);
		return d.AddDays(-(((int)d.DayOfWeek - (int)first + 7) % 7));
	}

	internal static int Weeks(DateTime month, DayOfWeek first)
	{
		DateTime start = FirstShown(month, first), end = new DateTime(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month));
		return ((end - start).Days + 7) / 7;
	}

	protected override void OnRender(DrawingContext dc)
	{
		CultureInfo c = CultureInfo.CurrentCulture;
		DayOfWeek first = c.DateTimeFormat.FirstDayOfWeek;
		int weeks = Weeks(Month, first);
		double w = ActualWidth / 7.0, h = ActualHeight / (weeks + 1);
		DateTime d = FirstShown(Month, first);
		for (int i = 0; i < 7; i++)
		{
			string name = c.DateTimeFormat.GetShortestDayName((DayOfWeek)(((int)first + i) % 7));
			Put(name.Length > 1 ? name.Substring(0, 1).ToUpper(c) : name, i, 0, Tone.Ink2, FontWeights.SemiBold, Font * 0.92);
		}
		for (int k = 0; k < weeks * 7; k++, d = d.AddDays(1.0))
		{
			if (d.Month != Month.Month)
			{
				continue;
			}
			int col = k % 7, row = k / 7 + 1;
			bool today = d == Today;
			if (today)
			{
				double r = Math.Min(Math.Min(w, h) * 0.5, Font * 0.98);
				dc.DrawEllipse(Tone.Accent, null, new Point((col + 0.5) * w, (row + 0.5) * h), r, r);
			}
			bool rest = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
			Put(d.Day.ToString(CultureInfo.InvariantCulture), col, row, today ? (Tone.IsDark ? Dark : Brushes.White) : rest ? Tone.Ink2 : Tone.Ink, today ? FontWeights.Bold : FontWeights.SemiBold, Font);
		}

		void Put(string text, int col, int row, Brush ink, FontWeight weight, double size)
		{
			FormattedText t = new FormattedText(text, c, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), size, ink, 1.0);
			dc.DrawText(t, new Point((col + 0.5) * w - t.Width / 2.0, (row + 0.5) * h - t.Height / 2.0));
		}
	}

	private static readonly Brush Dark = WidgetTone.B(Color.FromRgb(0x1C, 0x14, 0x0E));
}

// Weather signs drawn in a few shapes: sun or moon, cloud, drops, flakes, a bolt, mist.
internal sealed class WidgetSky : FrameworkElement
{
	internal WidgetTone Tone = WidgetTone.Dark;

	private string _key = "clear";

	private bool _night;

	internal void Show(string? key, bool night)
	{
		if (_key != (key ?? "clear") || _night != night)
		{
			_key = key ?? "clear";
			_night = night;
			InvalidateVisual();
		}
	}

	private static readonly Brush Sun = WidgetTone.B(Color.FromRgb(0xF6, 0xB9, 0x4A)), Moon = WidgetTone.B(Color.FromRgb(0xE9, 0xDC, 0xB8)), Rain = WidgetTone.B(Color.FromRgb(0x8F, 0xA9, 0xC4)), Bolt = WidgetTone.B(Color.FromRgb(0xF2, 0xA4, 0x3A));

	private static readonly Brush CloudDark = WidgetTone.B(Color.FromRgb(0xD9, 0xD2, 0xCA)), CloudLight = WidgetTone.B(Color.FromRgb(0x8E, 0x88, 0x82));

	protected override void OnRender(DrawingContext dc)
	{
		double s = Math.Min(ActualWidth, ActualHeight) / 24.0;
		if (s <= 0.0)
		{
			return;
		}
		dc.PushTransform(new MatrixTransform(s, 0.0, 0.0, s, (ActualWidth - 24.0 * s) / 2.0, (ActualHeight - 24.0 * s) / 2.0));
		Brush cloud = Tone.IsDark ? CloudDark : CloudLight;
		switch (_key)
		{
			case "clear":
				Light(new Point(12.0, 12.0), 5.0, true);
				break;
			case "partly":
				Light(new Point(9.0, 8.5), 3.9, true);
				Cloud(0.0, 1.5);
				break;
			case "rain":
				Cloud(0.0, -2.5);
				Lines(Rain, 0.0);
				break;
			case "snow":
				Cloud(0.0, -2.5);
				for (int i = 0; i < 3; i++)
				{
					dc.DrawEllipse(Moon, null, new Point(8.0 + i * 4.2, 19.0 + (i % 2) * 2.2), 1.15, 1.15);
				}
				break;
			case "thunder":
				Cloud(0.0, -2.5);
				dc.DrawGeometry(Bolt, null, Flash);
				break;
			case "fog":
				Cloud(0.0, -3.5);
				Pen mist = new Pen(cloud, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
				dc.DrawLine(mist, new Point(5.0, 18.0), new Point(19.0, 18.0));
				dc.DrawLine(mist, new Point(7.5, 21.0), new Point(16.5, 21.0));
				break;
			default:
				Cloud(0.0, 0.0);
				break;
		}
		dc.Pop();

		void Light(Point c, double r, bool rays)
		{
			if (_night)
			{
				Geometry full = new EllipseGeometry(c, r + 1.0, r + 1.0), bite = new EllipseGeometry(new Point(c.X + r * 0.62, c.Y - r * 0.45), r * 0.95, r * 0.95);
				dc.DrawGeometry(Moon, null, Geometry.Combine(full, bite, GeometryCombineMode.Exclude, null));
				return;
			}
			dc.DrawEllipse(Sun, null, c, r, r);
			Pen ray = new Pen(Sun, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
			for (int i = 0; rays && i < 8; i++)
			{
				Vector d = new Vector(Math.Cos(i * Math.PI / 4.0), Math.Sin(i * Math.PI / 4.0));
				dc.DrawLine(ray, c + d * (r + 2.4), c + d * (r + 4.2));
			}
		}

		void Cloud(double x, double y)
		{
			dc.PushTransform(new TranslateTransform(x, y));
			dc.DrawGeometry(cloud, null, Puff);
			dc.Pop();
		}

		void Lines(Brush ink, double y)
		{
			Pen p = new Pen(ink, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
			for (int i = 0; i < 3; i++)
			{
				dc.DrawLine(p, new Point(8.6 + i * 4.0, 18.2 + y), new Point(7.4 + i * 4.0, 21.6 + y));
			}
		}
	}

	private static readonly Geometry Puff = Frozen("M7,19 A4.2,4.2 0 0 1 6.3,10.7 A6,6 0 0 1 17.6,9.6 A4.8,4.8 0 0 1 17.8,19 Z"), Flash = Frozen("M12.8,14.8 L8.8,19.6 L11.6,19.6 L10.4,23.4 L15,18.2 L12.2,18.2 Z");

	private static Geometry Frozen(string path)
	{
		Geometry g = Geometry.Parse(path);
		g.Freeze();
		return g;
	}
}

// A thin rounded bar that fills with a share.
internal sealed class WidgetBar : FrameworkElement
{
	internal WidgetTone Tone = WidgetTone.Dark;

	internal double From, To;

	internal Brush? Ink;

	protected override void OnRender(DrawingContext dc)
	{
		double r = ActualHeight / 2.0;
		dc.DrawRoundedRectangle(Tone.Track, null, new Rect(0.0, 0.0, ActualWidth, ActualHeight), r, r);
		double a = Math.Clamp(From, 0.0, 1.0) * ActualWidth, b = Math.Clamp(To, 0.0, 1.0) * ActualWidth;
		if (b > a)
		{
			dc.DrawRoundedRectangle(Ink ?? Tone.Accent, null, new Rect(Math.Min(a, ActualWidth - ActualHeight), 0.0, Math.Max(ActualHeight, b - a), ActualHeight), r, r);
		}
	}
}

// ===== clock

internal sealed class ClockView : WidgetView
{
	private WidgetDial? _dial;

	private TextBlock? _time, _date;

	private static DateTime Now(bool sample) => sample ? new DateTime(2026, 12, 27, 10, 9, 0) : DateTime.Now;

	internal override FrameworkElement Build()
	{
		_dial = null;
		_time = _date = null;
		if (Size == "S")
		{
			return _dial = new WidgetDial { Tone = Tone, Margin = new Thickness(13.0) };
		}
		if (Size == "M")
		{
			StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0.0, 0.0, 0.0, 6.0) };
			_time = Text("", 76.0, at: HorizontalAlignment.Center);
			_time.FontFamily = Thin;
			_time.LineHeight = 82.0;
			_time.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
			_date = Text("", 15.0, Tone.Ink2, at: HorizontalAlignment.Center);
			s.Children.Add(_time);
			s.Children.Add(_date);
			return s;
		}
		DockPanel d = new DockPanel { Margin = new Thickness(18.0, 18.0, 18.0, 14.0) };
		_date = Text("", 16.0, Tone.Ink2, FontWeights.SemiBold, HorizontalAlignment.Center);
		_date.Margin = new Thickness(0.0, 10.0, 0.0, 0.0);
		DockPanel.SetDock(_date, Dock.Bottom);
		d.Children.Add(_date);
		d.Children.Add(_dial = new WidgetDial { Tone = Tone });
		return d;
	}

	internal override void Refresh()
	{
		DateTime now = Now(Sample);
		if (_dial != null)
		{
			_dial.Time = now;
			_dial.InvalidateVisual();
		}
		if (_time != null)
		{
			_time.Text = now.ToString("t", Local);
		}
		if (_date != null)
		{
			_date.Text = Cap(now.ToString("dddd d MMMM", Local));
		}
	}

	internal override long Next(long now) => NextMinute(now);
}

// ===== calendar

internal sealed class CalendarView : WidgetView
{
	private TextBlock? _day, _name, _month;

	private WidgetMonth? _grid;

	private StackPanel? _events;

	private int _away;

	private DateTime Today => Sample ? new DateTime(2026, 12, 27) : DateTime.Today;

	internal override FrameworkElement Build()
	{
		_away = 0;
		_events = null;
		_grid = null;
		_day = _name = _month = null;
		if (Size == "L")
		{
			DockPanel d = new DockPanel { Margin = new Thickness(18.0, 14.0, 18.0, 14.0) };
			_month = Text("", 17.0, Tone.Accent, FontWeights.SemiBold);
			_month.Margin = new Thickness(6.0, 0.0, 0.0, 8.0);
			_month.MouseLeftButtonUp += delegate { Turn(-_away); };
			DockPanel.SetDock(_month, Dock.Top);
			d.Children.Add(_month);
			_events = new StackPanel();
			DockPanel.SetDock(_events, Dock.Bottom);
			d.Children.Add(_events);
			d.Children.Add(_grid = new WidgetMonth { Tone = Tone, Font = 14.0 });
			return Wheel(d);
		}
		StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Width = 132.0, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(18.0, 0.0, 0.0, 4.0) };
		_name = Text("", 14.0, Tone.Accent, FontWeights.SemiBold);
		_day = Text("", 62.0);
		_day.FontFamily = Thin;
		_day.LineHeight = 66.0;
		_day.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
		_day.Margin = new Thickness(-3.0, 0.0, 0.0, 0.0);
		_month = Text("", 14.0, Tone.Ink2);
		s.Children.Add(_name);
		s.Children.Add(_day);
		s.Children.Add(_month);
		if (Size == "S")
		{
			return s;
		}
		Grid g = new Grid();
		g.Children.Add(s);
		g.Children.Add(_grid = new WidgetMonth { Tone = Tone, Font = 11.0, Width = 176.0, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0.0, 12.0, 14.0, 12.0) });
		return Wheel(g);
	}

	private FrameworkElement Wheel(Panel p)
	{
		p.Background = Look.HitOnly;
		p.MouseWheel += delegate(object sender, MouseWheelEventArgs e)
		{
			e.Handled = true;
			Turn(e.Delta > 0 ? -1 : 1);
		};
		return p;
	}

	private void Turn(int by)
	{
		_away = Math.Clamp(_away + by, -1200, 1200);
		Refresh();
	}

	internal override void Refresh()
	{
		DateTime t = Today, m = new DateTime(t.Year, t.Month, 1).AddMonths(_away);
		if (_name != null)
		{
			_name.Text = Cap(t.ToString("dddd", Local));
			_day!.Text = t.Day.ToString(Local);
			_month!.Text = Cap(m.ToString(_away == 0 ? "MMMM" : "MMMM yyyy", Local));
		}
		else if (_month != null)
		{
			_month.Text = Cap(m.ToString("MMMM yyyy", Local));
		}
		if (_grid != null)
		{
			_grid.Month = m;
			_grid.Today = t;
			_grid.InvalidateVisual();
		}
		if (_events != null && !Sample && GoogleAuth.HasCalendarAccess)
		{
			Agenda();
		}
	}

	private long _asked = long.MinValue / 2;

	private async void Agenda()
	{
		if (Environment.TickCount64 - _asked < 600000)
		{
			return;
		}
		_asked = Environment.TickCount64;
		try
		{
			GoogleServices.AgendaSnapshot? a = await GoogleServices.GetAgendaSnapshotAsync();
			if (a == null || _events == null)
			{
				return;
			}
			_events.Children.Clear();
			foreach (GoogleServices.AgendaEvent e in a.Events.Where(e => e.End > DateTimeOffset.Now).OrderBy(e => e.Start).Take(2))
			{
				TextBlock line = Text((e.AllDay ? e.Start.ToString("ddd", Local) : e.Start.ToLocalTime().ToString(e.Start.LocalDateTime.Date == DateTime.Today ? "t" : "ddd t", Local)) + "  " + e.Title, 12.5, Tone.Ink2);
				line.Margin = new Thickness(6.0, 4.0, 0.0, 0.0);
				_events.Children.Add(line);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: agenda: " + ex.Message);
		}
	}

	internal override long Next(long now) => _events != null && !Sample && GoogleAuth.HasCalendarAccess ? now + 600000 : NextDay(now);

	private static long NextDay(long now)
	{
		DateTime t = DateTime.Now;
		return now + Math.Min(3600000L, (long)(t.Date.AddDays(1.0) - t).TotalMilliseconds + 1000L);   // hourly at most, for changes of the clock
	}
}

// ===== weather

internal static class WidgetWeather
{
	private sealed class Place
	{
		internal WeatherService.Result? Now;

		internal long Asked = long.MinValue / 2;

		internal bool Busy;
	}

	private static readonly Dictionary<string, Place> Places = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);

	// What is known now; asks again when it is older than half an hour, and tells the cards when the answer is there.
	internal static WeatherService.Result? For(string city)
	{
		if (!Places.TryGetValue(city, out Place? p))
		{
			Places[city] = p = new Place();
		}
		long now = Environment.TickCount64;
		if (!p.Busy && now - p.Asked > 1800000)
		{
			p.Busy = true;
			Ask(city, p);
		}
		return p.Now;
	}

	private static async void Ask(string city, Place p)
	{
		bool got = false;
		try
		{
			if (p.Now == null)
			{
				WeatherService.Result? kept = await Task.Run(() => WeatherService.LoadCached(city));
				if (kept != null)
				{
					p.Now = kept;
					Widgets.Refresh("weather");
				}
				if (kept is { IsStale: false, Days.Length: > 0 })
				{
					got = true;
					return;
				}
			}
			WeatherService.Result? r = await Task.Run(() => WeatherService.GetAsync(city));
			if (r != null)
			{
				got = true;
				p.Now = r;
				Widgets.Refresh("weather");
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: weather: " + ex.Message);
		}
		finally
		{
			p.Busy = false;
			p.Asked = Environment.TickCount64 - (got ? 0L : 1800000L - 120000L);   // no answer: again in two minutes
		}
	}
}

internal sealed class WeatherView : WidgetView
{
	private TextBlock? _city, _now, _says, _range;

	private WidgetSky? _sky;

	private Panel? _days;

	private string City => Item.Get("city") ?? SettingsStore.FastSnapshot.WeatherCity;

	internal override FrameworkElement Build()
	{
		_days = null;
		_city = Text("", 14.0, weight: FontWeights.SemiBold);
		_now = Text("", Size == "L" ? 56.0 : 46.0);
		_now.FontFamily = Thin;
		_now.LineHeight = Size == "L" ? 62.0 : 50.0;
		_now.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
		_now.Margin = new Thickness(-2.0, 0.0, 0.0, 0.0);
		_says = Text("", 12.5);
		_range = Text("", 12.5, Tone.Ink2);
		_sky = new WidgetSky { Tone = Tone, Width = 26.0, Height = 26.0 };
		if (Size == "S")
		{
			DockPanel s = new DockPanel { Margin = new Thickness(16.0, 13.0, 14.0, 13.0), LastChildFill = false };
			foreach (FrameworkElement top in new FrameworkElement[] { _city, _now })
			{
				DockPanel.SetDock(top, Dock.Top);
				s.Children.Add(top);
			}
			foreach (FrameworkElement low in new FrameworkElement[] { _range, _says, _sky })
			{
				DockPanel.SetDock(low, Dock.Bottom);
				s.Children.Add(low);
			}
			_sky.HorizontalAlignment = HorizontalAlignment.Left;
			_sky.Margin = new Thickness(-2.0, 0.0, 0.0, 2.0);
			return s;
		}
		DockPanel all = new DockPanel { Margin = new Thickness(18.0, 13.0, 18.0, 13.0) };
		Grid head = new Grid();
		StackPanel left = new StackPanel();
		left.Children.Add(_city);
		left.Children.Add(_now);
		StackPanel right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
		_sky.HorizontalAlignment = HorizontalAlignment.Right;
		_says.HorizontalAlignment = _range.HorizontalAlignment = HorizontalAlignment.Right;
		_says.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
		_sky.Width = _sky.Height = Size == "L" ? 34.0 : 26.0;
		right.Children.Add(_sky);
		right.Children.Add(_says);
		right.Children.Add(_range);
		head.Children.Add(left);
		head.Children.Add(right);
		DockPanel.SetDock(head, Dock.Top);
		all.Children.Add(head);
		_days = Size == "L" ? new System.Windows.Controls.Primitives.UniformGrid { Columns = 1, Margin = new Thickness(0.0, 10.0, 0.0, 0.0) } : new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(-8.0, 0.0, -8.0, 0.0) };
		all.Children.Add(_days);
		return all;
	}

	private static readonly WeatherService.Result Pretended = new WeatherService.Result(17.0, "Partly cloudy", 19.0, 11.0, "Athens", ConditionKey: "partly", Days: new[]
	{
		new WeatherService.Day(new DateTime(2026, 12, 27), 19, 11, "partly"), new WeatherService.Day(new DateTime(2026, 12, 28), 18, 10, "clear"), new WeatherService.Day(new DateTime(2026, 12, 29), 15, 9, "rain"),
		new WeatherService.Day(new DateTime(2026, 12, 30), 12, 6, "thunder"), new WeatherService.Day(new DateTime(2026, 12, 31), 13, 7, "cloudy"), new WeatherService.Day(new DateTime(2027, 1, 1), 16, 8, "clear")
	});

	internal override void Refresh()
	{
		if (_city == null)
		{
			return;
		}
		WeatherService.Result? known = Sample ? Pretended : WidgetWeather.For(City);
		if (known is not WeatherService.Result r)
		{
			_city.Text = City;
			_now!.Text = "–";
			_says!.Text = "Looking for the weather";
			_range!.Text = "";
			return;
		}
		bool f = !Sample && string.Equals(SettingsStore.FastSnapshot.WeatherUnits, "F", StringComparison.OrdinalIgnoreCase);
		_city.Text = string.IsNullOrWhiteSpace(r.City) ? City : r.City;
		_now!.Text = Deg(r.TempC, f);
		_says!.Text = r.Description;
		_range!.Text = r.HiC is double hi && r.LoC is double lo ? "↑ " + Deg(hi, f) + "  ↓ " + Deg(lo, f) : "";
		DateTime day = Sample ? new DateTime(2026, 12, 27) : DateTime.Today;
		bool night = !Sample && r.SunriseLocal is DateTimeOffset up && r.SunsetLocal is DateTimeOffset down && (DateTime.Now.TimeOfDay < up.TimeOfDay || DateTime.Now.TimeOfDay > down.TimeOfDay);
		_sky!.Show(r.ConditionKey, night);
		if (_days == null)
		{
			return;
		}
		_days.Children.Clear();
		WeatherService.Day[] ahead = (r.Days ?? Array.Empty<WeatherService.Day>()).Where(d => d.Date >= day).Take(Size == "L" ? 6 : 5).ToArray();
		double least = ahead.Length == 0 ? 0.0 : ahead.Min(d => d.Lo), most = ahead.Length == 0 ? 1.0 : Math.Max(least + 1.0, ahead.Max(d => d.Hi));
		foreach (WeatherService.Day d in ahead)
		{
			string name = d.Date == day ? "Today" : Cap(d.Date.ToString("ddd", Local)).TrimEnd('.');
			WidgetSky sky = new WidgetSky { Tone = Tone, Width = 22.0, Height = 22.0 };
			sky.Show(d.Key, false);
			if (Size == "M")
			{
				StackPanel c = new StackPanel();
				c.Children.Add(Text(name, 11.0, Tone.Ink2, FontWeights.SemiBold, HorizontalAlignment.Center));
				sky.Margin = new Thickness(0.0, 3.0, 0.0, 3.0);
				c.Children.Add(sky);
				TextBlock both = Text(Deg(d.Hi, f), 12.0, weight: FontWeights.SemiBold, at: HorizontalAlignment.Center);
				both.Inlines.Add(new System.Windows.Documents.Run(" " + Deg(d.Lo, f)) { Foreground = Tone.Ink2, FontWeight = FontWeights.Normal });
				c.Children.Add(both);
				_days.Children.Add(c);
				continue;
			}
			Grid row = new Grid { VerticalAlignment = VerticalAlignment.Center };
			foreach (double w in new[] { 62.0, 34.0, 38.0, 0.0, 38.0 })
			{
				row.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0.0 ? new GridLength(1.0, GridUnitType.Star) : new GridLength(w) });
			}
			TextBlock when = Text(name, 13.5, weight: FontWeights.SemiBold), low = Text(Deg(d.Lo, f), 13.5, Tone.Ink2, at: HorizontalAlignment.Right), high = Text(Deg(d.Hi, f), 13.5, weight: FontWeights.SemiBold, at: HorizontalAlignment.Right);
			WidgetBar bar = new WidgetBar { Tone = Tone, Height = 5.0, From = (d.Lo - least) / (most - least), To = (d.Hi - least) / (most - least), Margin = new Thickness(10.0, 0.0, 0.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
			FrameworkElement[] cells = { when, sky, low, bar, high };
			for (int i = 0; i < cells.Length; i++)
			{
				Grid.SetColumn(cells[i], i);
				cells[i].VerticalAlignment = VerticalAlignment.Center;
				row.Children.Add(cells[i]);
			}
			_days.Children.Add(row);
		}
	}

	private static string Deg(double c, bool f) => Math.Round(f ? c * 1.8 + 32.0 : c).ToString("0", CultureInfo.InvariantCulture) + "°";

	internal override long Next(long now) => now + 300000;

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("City: " + City, 0xE707, delegate
		{
			string? said = TextPrompt.Show("City for this card (empty: the launcher's own)", Item.Get("city") ?? "", "Weather");
			if (said == null)
			{
				return;
			}
			if (said.Trim().Length == 0)
			{
				Item.Set.Remove("city");
			}
			else
			{
				Item.Set["city"] = said.Trim();
			}
			Changed?.Invoke();
			Refresh();
		}));
	}
}

// ===== system

internal sealed class SystemView : WidgetView
{
	private static readonly PerfMonitor Meter = new PerfMonitor();

	private static long _measured = long.MinValue / 2;

	private static int _measuring;

	private WidgetRing? _cpu, _ram, _disk;

	private TextBlock? _down, _up, _on;

	internal override bool OnlyWhenSeen => true;

	internal override FrameworkElement Build()
	{
		_disk = null;
		_on = null;
		double side = Size == "S" ? 62.0 : Size == "M" ? 84.0 : 92.0;
		_cpu = Ring("CPU", side);
		_ram = Ring("Memory", side);
		_down = Text("", 12.5, Tone.Ink2);
		_up = Text("", 12.5, Tone.Ink2);
		if (Size == "S")
		{
			_ram.Label = "RAM";
			StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			System.Windows.Controls.Primitives.UniformGrid two = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(10.0, 0.0, 10.0, 10.0) };
			two.Children.Add(_cpu);
			two.Children.Add(_ram);
			s.Children.Add(two);
			_down.Margin = _up.Margin = new Thickness(20.0, 0.0, 0.0, 0.0);
			s.Children.Add(_down);
			s.Children.Add(_up);
			return s;
		}
		_disk = Ring(Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\'), side);
		System.Windows.Controls.Primitives.UniformGrid three = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
		three.Children.Add(_cpu);
		three.Children.Add(_ram);
		three.Children.Add(_disk);
		DockPanel all = new DockPanel { Margin = new Thickness(14.0, Size == "M" ? 16.0 : 22.0, 14.0, 14.0) };
		DockPanel.SetDock(three, Dock.Top);
		all.Children.Add(three);
		if (Size == "M")
		{
			System.Windows.Controls.Primitives.UniformGrid net = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0.0, 0.0, 0.0, 2.0) };
			_down.HorizontalAlignment = _up.HorizontalAlignment = HorizontalAlignment.Center;
			net.Children.Add(_down);
			net.Children.Add(_up);
			all.Children.Add(net);
			return all;
		}
		StackPanel rows = new StackPanel { Margin = new Thickness(8.0, 22.0, 8.0, 0.0) };
		_on = Text("", 13.5, Tone.Ink, FontWeights.SemiBold);
		_down.FontSize = _up.FontSize = 13.5;
		_down.Foreground = _up.Foreground = Tone.Ink;
		_down.FontWeight = _up.FontWeight = FontWeights.SemiBold;
		rows.Children.Add(Row("Download", _down));
		rows.Children.Add(Row("Upload", _up));
		rows.Children.Add(Row("On for", _on));
		rows.Children.Add(Row("Processor", Text(ProcessorName(), 13.5, Tone.Ink, FontWeights.SemiBold)));
		all.Children.Add(rows);
		return all;
	}

	private FrameworkElement Row(string name, TextBlock value)
	{
		DockPanel d = new DockPanel { Height = 36.0 };
		TextBlock n = Text(name, 13.5, Tone.Ink2);
		n.VerticalAlignment = value.VerticalAlignment = VerticalAlignment.Center;
		value.HorizontalAlignment = HorizontalAlignment.Right;
		value.Margin = new Thickness(16.0, 0.0, 0.0, 0.0);
		DockPanel.SetDock(n, Dock.Left);
		d.Children.Add(n);
		d.Children.Add(value);
		return new Border { BorderBrush = Tone.Lift2, BorderThickness = new Thickness(0.0, 1.0, 0.0, 0.0), Child = d };
	}

	private string ProcessorName()
	{
		if (Sample)
		{
			return "8 cores";
		}
		try
		{
			using Microsoft.Win32.RegistryKey? k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0");
			string name = (k?.GetValue("ProcessorNameString") as string ?? "").Trim();
			int cut = name.IndexOf(" with ", StringComparison.OrdinalIgnoreCase);
			cut = cut < 0 ? name.IndexOf(" CPU @", StringComparison.OrdinalIgnoreCase) : cut;
			name = (cut > 0 ? name.Substring(0, cut) : name).Replace("(R)", "").Replace("(TM)", "").Replace(" Processor", "");
			return name.Length > 0 ? name : Environment.ProcessorCount + " threads";
		}
		catch
		{
			return Environment.ProcessorCount + " threads";
		}
	}

	private WidgetRing Ring(string label, double side) => new WidgetRing { Tone = Tone, Label = label, Width = side, Height = side };

	internal override void Refresh()
	{
		if (Sample)
		{
			Show(0.24, 0.47, 0.62, 1258291.0, 86016.0);
			return;
		}
		Show(Meter.CpuPercent / 100.0, Meter.RamPercent / 100.0, _full, Meter.DownBytesPerSec, Meter.UpBytesPerSec);
		long now = Environment.TickCount64;
		if (now - _measured < 1500 || Interlocked.Exchange(ref _measuring, 1) != 0)
		{
			return;
		}
		bool disk = now - _diskAt > 60000;
		Task.Run(delegate
		{
			try
			{
				Meter.Update();
				if (disk)
				{
					DriveInfo c = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
					_full = 1.0 - (double)c.TotalFreeSpace / c.TotalSize;
					_diskAt = now;
				}
			}
			catch
			{
			}
			finally
			{
				_measured = Environment.TickCount64;
				Volatile.Write(ref _measuring, 0);
			}
		});
	}

	private static double _full;

	private static long _diskAt = long.MinValue / 2;

	private void Show(double cpu, double ram, double disk, double down, double up)
	{
		_cpu!.Share = cpu;
		_ram!.Share = ram;
		if (_disk != null)
		{
			_disk.Share = disk;
		}
		_down!.Text = (_on != null ? "" : "↓ ") + PerfMonitor.Rate(down);
		_up!.Text = (_on != null ? "" : "↑ ") + PerfMonitor.Rate(up);
		if (_on != null)
		{
			TimeSpan t = Sample ? TimeSpan.FromMinutes(385) : TimeSpan.FromMilliseconds(Environment.TickCount64);
			_on.Text = t.TotalDays >= 1.0 ? $"{(int)t.TotalDays} d {t.Hours} h" : $"{t.Hours} h {t.Minutes} min";
		}
	}

	internal override long Next(long now) => now + 2000;

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Task Manager", 0xE9D9, ActivityWindow.OpenTaskManager));
	}
}

// ===== drives

internal sealed class DrivesView : WidgetView
{
	private readonly record struct Drive(string Letter, string Name, long Free, long All);

	private Grid? _host;

	private Drive[] _shown = Array.Empty<Drive>();

	internal override FrameworkElement Build()
	{
		_shown = Array.Empty<Drive>();
		return _host = new Grid();
	}

	internal override void Refresh()
	{
		if (Sample)
		{
			Show(new[] { new Drive("C:", "System", 212L << 30, 931L << 30), new Drive("D:", "Projects", 640L << 30, 1863L << 30), new Drive("H:", "Games", 96L << 30, 953L << 30) });
			return;
		}
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		Task.Run(delegate
		{
			List<Drive> list = new List<Drive>();
			foreach (DriveInfo d in DriveInfo.GetDrives())
			{
				try
				{
					if (d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady && d.TotalSize > 0)
					{
						list.Add(new Drive(d.Name.TrimEnd('\\'), string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Local disk" : d.VolumeLabel, d.TotalFreeSpace, d.TotalSize));
					}
				}
				catch
				{
				}
			}
			string own = Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
			Drive[] sorted = list.OrderBy(d => d.Letter == own ? 0 : 1).ThenBy(d => d.Letter, StringComparer.Ordinal).ToArray();
			ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate { Show(sorted); });
		});
	}

	private static string Space(long bytes) => bytes >= 1L << 40 ? (bytes / (double)(1L << 40)).ToString("0.0", CultureInfo.InvariantCulture) + " TB" : (bytes / (double)(1L << 30)).ToString("0", CultureInfo.InvariantCulture) + " GB";

	private void Show(Drive[] drives)
	{
		if (_host == null || drives.Length == 0 || (drives.Length == _shown.Length && drives.Zip(_shown).All(p => p.First.Letter == p.Second.Letter && p.First.Name == p.Second.Name && Space(p.First.Free) == Space(p.Second.Free))))
		{
			return;
		}
		_shown = drives;
		_host.Children.Clear();
		if (Size == "S")
		{
			Drive d = drives.FirstOrDefault(x => x.Letter == Item.Get("drive"), drives[0]);
			StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			s.Children.Add(new WidgetRing { Tone = Tone, Label = d.Letter, Share = 1.0 - (double)d.Free / d.All, Width = 92.0, Height = 92.0 });
			TextBlock free = Text(Space(d.Free) + " free", 12.5, Tone.Ink2, at: HorizontalAlignment.Center);
			free.Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
			s.Children.Add(free);
			_host.Children.Add(Click(s, d.Letter));
			return;
		}
		System.Windows.Controls.Primitives.UniformGrid list = new System.Windows.Controls.Primitives.UniformGrid { Columns = 1, Margin = new Thickness(18.0, 10.0, 18.0, 10.0), VerticalAlignment = Size == "L" && drives.Length < 6 ? VerticalAlignment.Top : VerticalAlignment.Stretch };
		foreach (Drive d in drives.Take(Size == "L" ? 7 : 3))
		{
			DockPanel row = new DockPanel();
			TextBlock name = Text(d.Letter + "  " + d.Name, 13.0, weight: FontWeights.SemiBold), free = Text(Space(d.Free) + " free", 12.5, Tone.Ink2);
			free.HorizontalAlignment = HorizontalAlignment.Right;
			DockPanel.SetDock(free, Dock.Right);
			row.Children.Add(free);
			row.Children.Add(name);
			double full = 1.0 - (double)d.Free / d.All;
			StackPanel two = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0.0, Size == "L" ? 5.0 : 0.0, 0.0, Size == "L" ? 5.0 : 0.0) };
			two.Children.Add(row);
			two.Children.Add(new WidgetBar { Tone = Tone, Height = 6.0, To = full, Ink = full >= 0.9 ? Full : null, Margin = new Thickness(0.0, 6.0, 0.0, 0.0) });
			list.Children.Add(Click(two, d.Letter));
		}
		_host.Children.Add(list);
	}

	private static readonly Brush Full = WidgetTone.B(Color.FromRgb(0xE0, 0x6C, 0x55));

	private FrameworkElement Click(FrameworkElement inner, string letter)
	{
		Border b = new Border { Background = Look.HitOnly, Child = inner, ToolTip = "Open " + letter };
		b.MouseLeftButtonUp += delegate { ShellLaunch.Run(delegate { AppLauncher.TryLaunch(letter + "\\", null, null, false, out _); }); };
		return b;
	}

	internal override long Next(long now) => now + 60000;

	internal override void Menu(ContextMenu m)
	{
		if (Size != "S")
		{
			return;
		}
		foreach (Drive d in _shown.Take(8))
		{
			m.Items.Add(TaskbarContextMenu.Choice(d.Letter + "  " + d.Name, d.Letter == (Item.Get("drive") ?? _shown[0].Letter), delegate
			{
				Item.Set["drive"] = d.Letter;
				Changed?.Invoke();
				_shown = Array.Empty<Drive>();
				Refresh();
			}));
		}
	}
}

// ===== apps

internal sealed class AppsView : WidgetView
{
	private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

	private Grid? _host;

	private string _shown = "";

	private readonly List<(string? Key, UIElement Dot)> _dots = new List<(string?, UIElement)>();

	private int Room => Size == "L" ? 16 : Size == "M" ? 8 : 4;

	// The user's own choice, or null: the ones in use at this hour.
	private List<PinnedApp>? Own()
	{
		try
		{
			return Item.Get("apps") is string s ? JsonSerializer.Deserialize<List<PinnedApp>>(s, Json) : null;
		}
		catch
		{
			return null;
		}
	}

	private void Keep(List<PinnedApp>? list)
	{
		if (list == null || list.Count == 0)
		{
			Item.Set.Remove("apps");
		}
		else
		{
			Item.Set["apps"] = JsonSerializer.Serialize(list, Json);
		}
		Changed?.Invoke();
		Refresh();
	}

	// What is used now, then what is pinned to the bar.
	private List<PinnedApp> Automatic(int room)
	{
		List<PinnedApp> pins = TaskbarPins.Load(), list = new List<PinnedApp>();
		HashSet<string> have = new HashSet<string>(StringComparer.Ordinal);
		foreach (string key in Habits.On ? Habits.Usual(DateTime.Now, room) : new List<string>())
		{
			PinnedApp? p = pins.FirstOrDefault(x => Habits.KeyFor(x) == key);
			if (p == null && Habits.Programs.ByKey.TryGetValue(key, out AppEntry? a))
			{
				p = new PinnedApp { Name = a.Name, LaunchPath = a.LaunchPath };
			}
			if (p != null && have.Add(key))
			{
				list.Add(p);
			}
		}
		foreach (PinnedApp p in pins)
		{
			if (list.Count < room && have.Add(Habits.KeyFor(p) ?? p.LaunchPath))
			{
				list.Add(p);
			}
		}
		return list;
	}

	internal override FrameworkElement Build()
	{
		_shown = "";
		return _host = new Grid { Background = Look.HitOnly };
	}

	internal override void Refresh()
	{
		if (_host == null)
		{
			return;
		}
		if (Sample)
		{
			string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
			Show(new[] { ("File Explorer", "explorer.exe"), ("Notepad", "System32\\notepad.exe"), ("Paint", "System32\\mspaint.exe"), ("Terminal", "System32\\cmd.exe"), ("Registry", "regedit.exe"), ("Tasks", "System32\\Taskmgr.exe"), ("Console", "System32\\mmc.exe"), ("Characters", "System32\\charmap.exe") }
				.Select(x => new PinnedApp { Name = x.Item1, LaunchPath = Path.Combine(win, x.Item2), ExePath = Path.Combine(win, x.Item2) }).Where(x => File.Exists(x.LaunchPath)).ToList());
			return;
		}
		Show((Own() ?? Automatic(Room)).Take(Room).ToList());
		foreach ((string? key, UIElement dot) in _dots)
		{
			dot.Visibility = key != null && Habits.IsOpen(key) ? Visibility.Visible : Visibility.Hidden;
		}
	}

	private void Show(List<PinnedApp> apps)
	{
		string now = string.Join("|", apps.Select(a => a.Name + "=" + a.LaunchPath + a.Args));
		if (now == _shown)
		{
			return;
		}
		_shown = now;
		_host!.Children.Clear();
		_dots.Clear();
		if (apps.Count == 0)
		{
			TextBlock t = Text("Drop an app here", 13.0, Tone.Ink2, at: HorizontalAlignment.Center);
			t.VerticalAlignment = VerticalAlignment.Center;
			_host.Children.Add(t);
			return;
		}
		if (Size == "S" && apps.Count == 1)
		{
			_host.Children.Add(Tile(apps[0], 72.0, true, 13.0));
			return;
		}
		System.Windows.Controls.Primitives.UniformGrid g = new System.Windows.Controls.Primitives.UniformGrid { Columns = Size == "S" ? 2 : 4, Rows = Size == "S" ? 2 : Size == "M" ? 2 : 4, Margin = Size == "S" ? new Thickness(10.0) : new Thickness(8.0, 6.0, 8.0, 4.0) };
		foreach (PinnedApp a in apps)
		{
			g.Children.Add(Tile(a, Size == "S" ? 46.0 : 40.0, Size != "S", 11.0));
		}
		_host.Children.Add(g);
	}

	private FrameworkElement Tile(PinnedApp a, double side, bool named, double font)
	{
		StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		Image icon = new Image { Width = side, Height = side, HorizontalAlignment = HorizontalAlignment.Center };
		RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
		IconLater(a, icon, (int)Math.Ceiling(side * 1.5));
		s.Children.Add(icon);
		if (named)
		{
			TextBlock n = Text(a.Name, font, Tone.Ink, at: HorizontalAlignment.Center);
			n.Margin = new Thickness(3.0, 3.0, 3.0, 0.0);
			s.Children.Add(n);
		}
		Border dot = new Border { Width = 4.0, Height = 4.0, CornerRadius = new CornerRadius(2.0), Background = Tone.Ink2, Margin = new Thickness(0.0, 2.0, 0.0, 0.0), HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Hidden };
		s.Children.Add(dot);
		string? key = Sample ? null : Habits.KeyFor(a);
		_dots.Add((key, dot));
		Border b = new Border { Background = Look.HitOnly, CornerRadius = new CornerRadius(12.0), Child = s, ToolTip = named ? null : a.Name, RenderTransformOrigin = new Point(0.5, 0.5) };
		System.Windows.Automation.AutomationProperties.SetName(b, a.Name);
		b.MouseEnter += delegate { b.Background = Tone.Lift; };
		b.MouseLeave += delegate { b.Background = Look.HitOnly; };
		b.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
		{
			e.Handled = true;
			Start(a, key);
		};
		return b;
	}

	// Its window comes forward when there is one; otherwise it is started.
	private static void Start(PinnedApp a, string? key)
	{
		if (key == null || !Habits.IsOpen(key))
		{
			TaskbarPins.LaunchPin(a);
			return;
		}
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		Habits.WindowOf(key, hwnd => ui.BeginInvoke(DispatcherPriority.Send, (Action)delegate
		{
			if (hwnd == 0 || !WindowList.TryActivate(hwnd))
			{
				TaskbarPins.LaunchPin(a);
			}
		}));
	}

	internal static void IconLater(PinnedApp a, Image into, int px)
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			into.Source = AppInventory.LoadIcon(a.ExePath ?? a.LaunchPath, px);
			return;
		}
		Dispatcher ui = into.Dispatcher;
		Thread t = new Thread(delegate()
		{
			try
			{
				ImageSource? i = TaskbarWindow.IconOf(a, px);
				if (i is Freezable { IsFrozen: false, CanFreeze: true } f)
				{
					f.Freeze();
				}
				if (i is Freezable { IsFrozen: true })
				{
					ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate { into.Source = i; });
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Widgets: icon '" + a.Name + "': " + ex.Message);
			}
		})
		{ IsBackground = true, Name = "WidgetIcon" };
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
	}

	internal override long Next(long now) => Item.Get("apps") == null ? NextMinute(now) + 9 * 60000L : long.MaxValue;   // what is usual changes with the hour

	internal override void Menu(ContextMenu m)
	{
		List<PinnedApp>? own = Own();
		m.Items.Add(TaskbarContextMenu.Check("Choose by itself, from my use", own == null, delegate(bool on) { Keep(on ? null : Automatic(Room)); }));
		List<PinnedApp> all = Automatic(Room);
		foreach (PinnedApp o in own ?? new List<PinnedApp>())
		{
			if (all.All(x => x.LaunchPath != o.LaunchPath || x.Args != o.Args))
			{
				all.Add(o);
			}
		}
		foreach (PinnedApp p in TaskbarPins.Load())
		{
			if (all.Count < 24 && all.All(x => x.LaunchPath != p.LaunchPath || x.Args != p.Args))
			{
				all.Add(p);
			}
		}
		MenuItem[] rows = all.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).Select(p => TaskbarContextMenu.Check(p.Name, (own ?? Automatic(Room)).Any(x => x.LaunchPath == p.LaunchPath && x.Args == p.Args), delegate(bool on)
		{
			List<PinnedApp> list = Own() ?? Automatic(Room);
			list.RemoveAll(x => x.LaunchPath == p.LaunchPath && x.Args == p.Args);
			if (on)
			{
				if (list.Count >= Room)
				{
					list.RemoveAt(list.Count - 1);
				}
				list.Add(p);
			}
			Keep(list);
		})).ToArray();
		m.Items.Add(TaskbarContextMenu.Sub("Apps", 0xE71D, rows.Cast<object>().ToArray()));
	}

	internal override bool Takes(IDataObject data) => ShellDropResolver.CanPin(data);

	internal override void Take(IDataObject data)
	{
		List<PinnedApp> list = Own() ?? Automatic(Room);
		foreach (PinnedApp p in ShellDropResolver.Resolve(data).Take(Room))
		{
			if (list.All(x => x.LaunchPath != p.LaunchPath || x.Args != p.Args))
			{
				if (list.Count >= Room)
				{
					list.RemoveAt(list.Count - 1);
				}
				list.Insert(0, p);
			}
		}
		Keep(list);
	}
}

// ===== notes

internal sealed class NotesView : WidgetView
{
	private TextBox? _text;

	private DispatcherTimer? _save;

	internal override FrameworkElement Build()
	{
		DockPanel d = new DockPanel { Margin = new Thickness(16.0, 12.0, 10.0, 10.0) };
		TextBlock head = Text("Notes", 13.0, Tone.Accent, FontWeights.SemiBold);
		head.Margin = new Thickness(0.0, 0.0, 0.0, 4.0);
		DockPanel.SetDock(head, Dock.Top);
		d.Children.Add(head);
		string text = Sample ? "Call Maria about Sunday\nMilk, coffee, bread\nVideo at 18:30" : Item.Get("text") ?? "";
		if (Sample)
		{
			TextBlock still = Text(text, 14.0);
			still.TextWrapping = TextWrapping.Wrap;
			d.Children.Add(still);
			return d;
		}
		FrameworkElementFactory inner = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
		_text = new TextBox
		{
			Template = new ControlTemplate(typeof(TextBox)) { VisualTree = inner },
			Text = text,
			AcceptsReturn = true,
			TextWrapping = TextWrapping.Wrap,
			Background = Look.HitOnly,
			BorderThickness = default,
			Foreground = Tone.Ink,
			CaretBrush = Tone.Ink,
			SelectionBrush = Tone.Accent,
			FontSize = 14.0,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			ContextMenu = null,
			MaxLength = 20000
		};
		System.Windows.Automation.AutomationProperties.SetName(_text, "Notes");
		_text.PreviewMouseDown += delegate
		{
			Owner?.StartWriting();
			_text.Focus();
		};
		_text.TextChanged += delegate
		{
			Item.Set["text"] = _text.Text;
			_save ??= Later();
			_save.Stop();
			_save.Start();
		};
		TextBlock hint = Text("Click to write", 14.0, Tone.Ink2);
		hint.IsHitTestVisible = false;
		hint.Margin = new Thickness(2.0, 0.0, 0.0, 0.0);
		hint.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
		_text.GotKeyboardFocus += delegate { hint.Visibility = Visibility.Collapsed; };
		_text.LostKeyboardFocus += delegate { hint.Visibility = _text.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
		Grid g = new Grid();
		g.Children.Add(hint);
		g.Children.Add(_text);
		d.Children.Add(g);
		return d;
	}

	private DispatcherTimer Later()
	{
		DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.0) };
		t.Tick += delegate
		{
			t.Stop();
			Changed?.Invoke();
		};
		return t;
	}

	internal override void Dispose()
	{
		if (_save is { IsEnabled: true })
		{
			_save.Stop();
			Changed?.Invoke();
		}
	}
}

// ===== photo

internal sealed class PhotoView : WidgetView
{
	private Grid? _host;

	internal override FrameworkElement Build() => _host = new Grid { Background = Look.HitOnly };

	internal override void Refresh()
	{
		if (_host == null)
		{
			return;
		}
		_host.Children.Clear();
		string? path = Sample ? TaskbarTheme.DiagnosticsWallpaperPath : Item.Get("path");
		if (path == null)
		{
			StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			s.Children.Add(new TextBlock { Text = ((char)0xE91B).ToString(), FontFamily = Symbols, FontSize = 30.0, Foreground = Tone.Ink2, HorizontalAlignment = HorizontalAlignment.Center });
			TextBlock t = Text("Choose a picture", 13.0, Tone.Ink2, at: HorizontalAlignment.Center);
			t.Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
			s.Children.Add(t);
			Border b = new Border { Background = Look.HitOnly, Child = s };
			b.MouseLeftButtonUp += delegate { Choose(); };
			_host.Children.Add(b);
			return;
		}
		(double w, double h) = Widgets.SizeOf(Size);
		Image into = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		RenderOptions.SetBitmapScalingMode(into, BitmapScalingMode.HighQuality);
		_host.Children.Add(into);
		if (Sample)
		{
			into.Source = Load(path, w, h);
			return;
		}
		Dispatcher ui = _host.Dispatcher;
		Task.Run(delegate
		{
			BitmapSource? made = null;
			try
			{
				made = Load(path, w * 1.5, h * 1.5);
			}
			catch (Exception ex)
			{
				Logger.Log("Widgets: photo: " + ex.Message);
			}
			ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				into.Source = made;
				if (made == null && _host != null)
				{
					TextBlock gone = Text("The picture is not there any more", 12.5, Tone.Ink2, at: HorizontalAlignment.Center);
					gone.TextWrapping = TextWrapping.Wrap;
					gone.VerticalAlignment = VerticalAlignment.Center;
					gone.Margin = new Thickness(16.0);
					_host.Children.Add(gone);
				}
			});
		});
	}

	// Only as many pixels as the card needs are kept.
	private static BitmapSource Load(string path, double w, double h)
	{
		using FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		BitmapFrame head = BitmapFrame.Create(f, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
		double k = Math.Min(1.0, Math.Max(w / head.PixelWidth, h / head.PixelHeight));
		int turn = 0;
		try
		{
			turn = (head.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") is ushort o ? o : 0;
		}
		catch
		{
		}
		int wide = Math.Max(16, (int)Math.Ceiling(head.PixelWidth * k));
		f.Position = 0;
		BitmapImage i = new BitmapImage();
		i.BeginInit();
		i.CacheOption = BitmapCacheOption.OnLoad;
		i.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
		i.DecodePixelWidth = wide;
		i.Rotation = turn switch { 6 => Rotation.Rotate90, 3 => Rotation.Rotate180, 8 => Rotation.Rotate270, _ => Rotation.Rotate0 };
		i.StreamSource = f;
		i.EndInit();
		i.Freeze();
		return i;
	}

	private void Choose()
	{
		Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Title = "Choose a picture", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.heic;*.tif;*.tiff|All files|*.*" };
		if (d.ShowDialog() == true)
		{
			Use(d.FileName);
		}
	}

	private void Use(string path)
	{
		Item.Set["path"] = path;
		Changed?.Invoke();
		Refresh();
	}

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Choose a picture", 0xE91B, Choose));
	}

	internal override bool Takes(IDataObject data) => data.GetDataPresent(DataFormats.FileDrop);

	internal override void Take(IDataObject data)
	{
		if (data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
		{
			Use(files[0]);
		}
	}
}
