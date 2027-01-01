#nullable enable

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// ===== what is playing, in any app (see NowPlaying)

internal sealed class MusicView : WidgetView
{
	private Border? _art;

	private TextBlock? _title, _by;

	private Button? _back, _play, _next;

	private bool _uses;

	private string _shown = "";

	// (a tile of 8.1 is its picture)
	internal override bool Bleeds => Tone.Tiles && Size != "M";

	internal override FrameworkElement Build()
	{
		if (!Sample && !_uses)
		{
			_uses = true;
			NowPlaying.Changed += Refresh;
			NowPlaying.Use();
		}
		_shown = "";
		_back = _next = null;
		double w = Room.Width, h = Room.Height;
		double side = Bleeds ? h : Size == "S" ? System.Math.Min(64.0, h - 42.0) : Size == "M" ? h : System.Math.Min(200.0, h - 112.0);
		_art = new Border { Width = Bleeds ? w : side, Height = side, CornerRadius = new CornerRadius(Tone.Tiles ? 0.0 : Size == "S" ? Tone.Inner : Tone.Mac ? 12.0 : Tone.Inner), BorderThickness = new Thickness(Tone.Seven ? 1.0 : 0.0), BorderBrush = Tone.Seven ? Edge : null };
		_title = Text("", Size == "S" ? Tone.Normal : Tone.Large, weight: Strong);
		_by = Text("", Size == "L" ? Tone.Normal + 1.0 : Tone.Normal, Tone.Ink2);
		_play = Round(0xE768, Size == "S" ? 36.0 : 44.0, "Play or pause", () => NowPlaying.Press(0), Size == "S" ? 14.0 : 17.0);
		if (Bleeds && Size == "S")
		{
			_play.Background = null;
			return new Grid { Children = { _art, new Border { Background = Dim, Width = 36.0, Height = 36.0, CornerRadius = new CornerRadius(18.0), Margin = new Thickness(12.0, 12.0, 0.0, 0.0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = _play } } };
		}
		if (Size == "S")
		{
			StackPanel low = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { _title, _by } };
			return new Grid { Children = { Put(_art, down: VerticalAlignment.Top, across: HorizontalAlignment.Left), Put(_play, 0.0, (side - 36.0) / 2.0, down: VerticalAlignment.Top, across: HorizontalAlignment.Right), low } };
		}
		_back = Round(0xE892, 36.0, "Previous", () => NowPlaying.Press(-1), 15.0, plain: true);
		_next = Round(0xE893, 36.0, "Next", () => NowPlaying.Press(1), 15.0, plain: true);
		StackPanel keys = new StackPanel { Orientation = Orientation.Horizontal, Children = { _back, Put(_play, 8.0, 0.0, 8.0), _next } };
		if (Size == "M")
		{
			_title.TextWrapping = TextWrapping.Wrap;
			_title.MaxHeight = 44.0;
			Grid right = new Grid { Children = { new StackPanel { VerticalAlignment = VerticalAlignment.Top, Children = { _title, Put(_by, 0.0, 1.0) } }, Put(keys, -10.0, down: VerticalAlignment.Bottom, across: HorizontalAlignment.Left) } };
			return new DockPanel { Children = { To(Put(_art, 0.0, 0.0, 16.0), Dock.Left), right } };
		}
		keys.HorizontalAlignment = HorizontalAlignment.Center;
		if (Bleeds)
		{
			_title.FontSize = 26.0;
			_title.FontFamily = Tone.Figures;
			StackPanel low = new StackPanel { Margin = new Thickness(Tone.Edge, 60.0, Tone.Edge, 30.0), Children = { _title, _by, Put(keys, -10.0, 8.0, across: HorizontalAlignment.Left) } };
			return new Grid { Children = { _art, new Border { Background = Shade, VerticalAlignment = VerticalAlignment.Bottom, Child = low } } };
		}
		_title.HorizontalAlignment = _by.HorizontalAlignment = HorizontalAlignment.Center;
		return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _art, Put(_title, 0.0, 12.0, 0.0, 1.0), _by, Put(keys, 0.0, 9.0) } };
	}

	private static readonly Brush Dim = WidgetTone.B(Color.FromArgb(0x80, 0x00, 0x00, 0x00)), Shade = WidgetTone.Fall((0x00000000, 0.0), (0x66000000, 0.35), (0x70000000, 1.0)), Edge = WidgetTone.B(Color.FromArgb(0xB0, 0x0A, 0x08, 0x07));

	// The light on the cover of a case, in Windows 7.
	private static readonly Brush Gloss = WidgetTone.Fall((0x50FFFFFF, 0.0), (0x10FFFFFF, 0.46), (0x00FFFFFF, 0.47), (0x00FFFFFF, 1.0));

	private static BitmapSource? _pretended;

	private static BitmapSource Pretended()
	{
		if (_pretended == null)
		{
			DrawingVisual v = new DrawingVisual();
			using (DrawingContext dc = v.RenderOpen())
			{
				dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xB3, 0x5A, 0x3A), Color.FromRgb(0x3A, 0x22, 0x3E), 60.0), null, new Rect(0.0, 0.0, 200.0, 200.0));
				dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xD0, 0xF6, 0xC9, 0x8A)), null, new Point(130.0, 78.0), 42.0, 42.0);
			}
			RenderTargetBitmap b = new RenderTargetBitmap(200, 200, 96.0, 96.0, PixelFormats.Pbgra32);
			b.Render(v);
			b.Freeze();
			_pretended = b;
		}
		return _pretended;
	}

	internal override void Refresh()
	{
		if (_art == null)
		{
			return;
		}
		NowPlaying.State? s = Sample ? new NowPlaying.State("Evening Light", "The Harbour Band", true, true, true, Pretended()) : NowPlaying.Current;
		string now = s?.Title + "\t" + s?.Artist;
		if (_shown.Length == 0 || _shown == now)
		{
			Fill(s);
		}
		else
		{
			Change(delegate { Fill(s); });   // another piece
		}
		_shown = now;
	}

	private void Fill(NowPlaying.State? s)
	{
		_title!.Text = s?.Title ?? "Nothing playing";
		_by!.Text = s?.Artist ?? "";
		if (Bleeds && Size == "S")
		{
			Name(s?.Title ?? "Nothing playing");
		}
		Show(_play!, s?.Playing == true ? 0xE769 : 0xE768, s?.Playing == true ? "Pause" : "Play");
		_play!.IsEnabled = s != null;
		_play.Opacity = s != null ? 1.0 : 0.45;
		if (_back != null)
		{
			_back.IsEnabled = s?.Back == true;
			_next!.IsEnabled = s?.Forward == true;
			_back.Opacity = _back.IsEnabled ? 1.0 : 0.35;
			_next.Opacity = _next.IsEnabled ? 1.0 : 0.35;
		}
		if (s?.Art != null)
		{
			ImageBrush b = new ImageBrush(s.Art) { Stretch = Stretch.UniformToFill };
			_art!.Background = b;
			_art.Child = Tone.Seven ? new Border { Background = Gloss } : null;
		}
		else
		{
			_art!.Background = Bleeds ? Look.HitOnly : Tone.Lift;
			_art.Child = Glyph(0xE8D6, System.Math.Min(_art.Width, _art.Height) * 0.34, Tone.Tiles ? Tone.Ink : Tone.Ink2);
		}
	}

	internal override void Dispose()
	{
		if (_uses)
		{
			_uses = false;
			NowPlaying.Changed -= Refresh;
			NowPlaying.Leave();
		}
	}
}
