#nullable enable

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Win81Layer;

// The volume and the brightness with the menu bar: a small card below its right end, as on a Mac, with the drawing and the
// name of the device that is being changed and its level.
internal sealed class LevelCard : Window
{
	private const double CardWidth = 288.0;

	private const double LevelWidth = 206.0;

	private readonly Border _picture = new Border { Width = 34.0, Height = 34.0, VerticalAlignment = VerticalAlignment.Center };

	private readonly TextBlock _name = new TextBlock { FontSize = 13.0, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };

	private readonly TextBlock _value = new TextBlock { FontSize = 12.0, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

	private readonly Border _track = new Border { Height = 6.0, CornerRadius = Look.SliderTrackRadius };

	private readonly Border _level = new Border { Height = 6.0, CornerRadius = Look.SliderTrackRadius, HorizontalAlignment = System.Windows.HorizontalAlignment.Left };

	private readonly RimBorder _card;

	private readonly DispatcherTimer _hide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500.0) };

	private string _drawn = "";

	private bool _leaving;

	internal LevelCard()
	{
		Title = "Level";
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.NoResize;
		ShowInTaskbar = false;
		Topmost = true;
		ShowActivated = false;
		AllowsTransparency = true;
		Background = Brushes.Transparent;
		Focusable = false;
		IsHitTestVisible = false;
		SizeToContent = SizeToContent.WidthAndHeight;
		UseLayoutRounding = true;
		FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
		Grid line = new Grid { Margin = new Thickness(0.0, 0.0, 0.0, 8.0) };
		line.Children.Add(_name);
		line.Children.Add(_value);
		_name.Margin = new Thickness(0.0, 0.0, 44.0, 0.0);
		Grid level = new Grid { Width = LevelWidth };
		level.Children.Add(_track);
		level.Children.Add(_level);
		StackPanel right = new StackPanel { Width = LevelWidth, Margin = new Thickness(12.0, 0.0, 0.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
		right.Children.Add(line);
		right.Children.Add(level);
		StackPanel row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
		row.Children.Add(_picture);
		row.Children.Add(right);
		_card = new RimBorder { Clear = true, Width = CardWidth, CornerRadius = Look.PanelRadius, BorderBrush = Look.Rim, BorderThickness = new Thickness(1.0), Padding = new Thickness(16.0, 12.0, 0.0, 14.0), Child = row };
		Content = _card;
		_hide.Tick += delegate
		{
			_hide.Stop();
			Leave();
		};
	}

	internal void ShowVolume(int pct, bool muted)
	{
		string kind = SoundNow.Kind;
		Put(SoundNow.Name.Length > 0 ? SoundNow.Name : "Sound", muted ? "Muted" : pct.ToString(), pct, muted, "sound " + kind, ink => SoundIcons.Draw(kind, 34.0, ink));
		Come();
	}

	internal void ShowBrightness(int pct)
	{
		Put("Brightness", pct.ToString(), pct, false, "sun", Sun);
		Come();
	}

	private static FrameworkElement Sun(Brush ink) => new TextBlock { Text = "\uE706", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 24.0, Foreground = ink, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

	private void Put(string name, string value, int pct, bool quiet, string picture, Func<Brush, FrameworkElement> draw)
	{
		MacSet t = MacTokens.Cards;
		Brush ink = t.Ink;
		_card.Background = t.PanelBody;
		_card.BorderBrush = t.Rim;
		_name.Text = name;
		_name.Foreground = ink;
		_value.Text = value;
		_value.Foreground = t.New ? t.Ink2 : ink;
		_value.Opacity = t.New ? 1.0 : 0.75;
		Typography.SetNumeralAlignment(_value, t.New ? FontNumeralAlignment.Tabular : FontNumeralAlignment.Normal);
		_track.Background = t.Wash3;
		_level.Background = quiet ? (t.Rest ? DarkRestPalette.OsdMuted : t.Wash3) : ink;
		To(Math.Round(LevelWidth * Math.Clamp(pct, 0, 100) / 100.0), picture.StartsWith("sun"));
		picture += t.Ink.Color;   // (drawn in the ink: once more when that is another)
		if (picture != _drawn)
		{
			_drawn = picture;
			_picture.Child = draw(ink);
		}
		_picture.Opacity = quiet ? 0.45 : 1.0;
	}

	// The new design: while the card stands there the level runs to its new place, ten keys in a row are one run.
	private readonly Spring _wide = new Spring(0.0, MacSprings.Of27.Control, 0.3);

	private bool _sun;

	private void To(double wide, bool sun)
	{
		if (!MacTokens.NewNow || !Motion.Enabled || Motion.Still || !IsVisible || _leaving || sun != _sun)
		{
			_sun = sun;
			_wide.Jump(wide);
			_level.Width = wide;
			return;
		}
		_wide.To(wide, MacSprings.Of27.Control);
		Frames.Run(Runs);
	}

	private bool Runs(double dt)
	{
		bool more = _wide.Step(dt);
		_level.Width = Math.Clamp(_wide.Value, 0.0, LevelWidth);
		return more;
	}

	internal double QaLevel => _level.Width;

	private void Come()
	{
		bool opening = !IsVisible;
		if (opening)
		{
			Opacity = 0.0;
		}
		Show();
		UpdateLayout();
		Screen screen = Screen.FromPoint(System.Windows.Forms.Cursor.Position);
		if (PresentationSource.FromVisual(this)?.CompositionTarget is CompositionTarget target)
		{
			double sx = target.TransformToDevice.M11, sy = target.TransformToDevice.M22;
			Left = screen.Bounds.Right / sx - ActualWidth - 10.0;
			Top = screen.Bounds.Top / sy + TaskbarWindow.MenuHeight + 8.0;
			if (NoticesSurface.Taken(screen) is { IsEmpty: false } cards && cards.Top < (Top + ActualHeight) * sy)
			{
				Left = cards.Left / sx - ActualWidth - 8.0;   // (beside the notifications, not over them)
			}
			if (opening)
			{
				_card.TakeGlass(new System.Drawing.Rectangle((int)Math.Round(Left * sx), (int)Math.Round(Top * sy), (int)Math.Round(_card.ActualWidth * sx), (int)Math.Round(_card.ActualHeight * sy)));
			}
		}
		_leaving = false;
		if (Bloom.On)
		{
			Opacity = 1.0;
			if (opening || Bloom.Going(_card))
			{
				Bloom.Open(_card, new Point(_card.ActualWidth - 30.0, 0.0), 0.86, now: 0.94);
			}
			_hide.Stop();
			_hide.Start();
			return;
		}
		BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, Motion.Dur(Motion.Tok.FadeInShort)), HandoffBehavior.SnapshotAndReplace);
		_hide.Stop();
		_hide.Start();
	}

	private void Leave()
	{
		_leaving = true;
		if (Bloom.On)
		{
			Bloom.Close(_card, delegate
			{
				if (_leaving)
				{
					Hide();
				}
			}, 0.9, now: 0.94);
			return;
		}
		DoubleAnimation a = new DoubleAnimation(0.0, Motion.Dur(Motion.Tok.FadeOutLong));
		a.Completed += delegate
		{
			if (_leaving)
			{
				Hide();
			}
		};
		BeginAnimation(OpacityProperty, a);
	}

	internal void QaLeave() => Leave();

	// Offscreen, for the pictures.
	internal FrameworkElement QaCard(string name, string kind, int pct, bool muted)
	{
		SoundNow.Take(name, kind);
		Put(kind == "sun" ? "Brightness" : name, muted ? "Muted" : pct.ToString(), pct, muted, kind, kind == "sun" ? Sun : ink => SoundIcons.Draw(kind, 34.0, ink));
		Content = null;
		_card.Measure(new Size(400.0, 200.0));
		_card.Arrange(new Rect(_card.DesiredSize));
		_card.UpdateLayout();
		return _card;
	}
}
