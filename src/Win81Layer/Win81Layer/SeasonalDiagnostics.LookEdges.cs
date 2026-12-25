#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// --looktest, the fine print: icons keep their soft edges, rounded edges have no gaps, bars can be taken hold of anywhere.
internal static partial class SeasonalDiagnostics
{
	private const string SettingsAppPath = "shell:AppsFolder\\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";

	// Each icon at the sizes the launcher uses, enlarged four times: straight from the loader, and scaled down from 256.
	private static (bool Ok, string Note) LookIcons(string png, IEnumerable<string> paths)
	{
		byte[] straight = { 0xF0, 0xF0, 0xF0, 0x40 };
		byte[] multiplied = { 0x3C, 0x3C, 0x3C, 0x40 };
		bool told = AppInventory.HasStraightAlpha(straight) && !AppInventory.HasStraightAlpha(multiplied);
		int[] sizes = { 40, 32, 24, 16 };
		int loaded = 0;
		int soft = 0;
		List<string> bad = new List<string>();
		DrawingVisual dv = new DrawingVisual();
		RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.NearestNeighbor);
		double y = 0.0;
		using (DrawingContext dc = dv.RenderOpen())
		{
			dc.DrawRectangle(new SolidColorBrush(DarkRestPalette.PopupColor), null, new Rect(0.0, 0.0, 660.0, 4000.0));
			foreach (string path in paths)
			{
				double x = 0.0;
				foreach (int px in sizes)
				{
					if (AppInventory.LoadIconExact(path, px) is not BitmapSource icon)
					{
						continue;
					}
					loaded++;
					(int partial, int wrong) = EdgePixels(icon);
					soft += partial > 0 ? 1 : 0;
					if (wrong > 0)
					{
						bad.Add(Path.GetFileName(path) + "@" + px + ":" + wrong);
					}
					dc.DrawImage(icon, new Rect(x, y, px * 4.0, px * 4.0));
					x += px * 4.0 + 8.0;
				}
				if (AppInventory.LoadIcon(path) is ImageSource large)
				{
					dc.DrawImage(W7Icons.Fit(large, 40), new Rect(x, y, 160.0, 160.0));
				}
				y += 168.0;
			}
		}
		SavePng(Render(dv, 660, (int)Math.Clamp(y, 1.0, 4000.0)), png);
		return (told && loaded > 0 && soft > 0 && bad.Count == 0, $"told={told} loaded={loaded} withSoftEdges={soft} impossible=[{string.Join(", ", bad.Take(6))}]");
	}

	// Half covered pixels, and those whose colour is brighter than their cover allows (what a misread alpha leaves).
	private static (int Partial, int Wrong) EdgePixels(BitmapSource icon)
	{
		bool multiplied = icon.Format == PixelFormats.Pbgra32;
		BitmapSource b = multiplied || icon.Format == PixelFormats.Bgra32 ? icon : new FormatConvertedBitmap(icon, PixelFormats.Bgra32, null, 0.0);
		byte[] p = new byte[b.PixelWidth * b.PixelHeight * 4];
		b.CopyPixels(p, b.PixelWidth * 4, 0);
		int partial = 0;
		int wrong = 0;
		for (int o = 0; o < p.Length; o += 4)
		{
			int a = p[o + 3];
			if (a is 0 or 255)
			{
				continue;
			}
			partial++;
			if (multiplied && Math.Max(p[o], Math.Max(p[o + 1], p[o + 2])) > a + 1)
			{
				wrong++;
			}
		}
		return (partial, wrong);
	}

	// The edge line around a rounded corner, row by row: how much lighter than the body it still is where it is weakest. A line
	// that breaks into dots, or fades out along the curve, scores near nothing.
	private static (bool Ok, string Note) LookEdge()
	{
		double ours = Weakest(new RimBorder());
		double plain = Weakest(new Border());
		return (ours >= 10.0 && ours > plain, $"weakest={ours:0.0}, WPF's own border={plain:0.0}");

		static double Weakest(Border b)
		{
			b.Width = b.Height = 60.0;
			b.CornerRadius = new CornerRadius(15.0);
			b.BorderThickness = new Thickness(1.0);
			b.BorderBrush = Look.Rim;
			b.Background = new SolidColorBrush(DarkRestPalette.PopupColor);
			b.Measure(new Size(60.0, 60.0));
			b.Arrange(new Rect(0.0, 0.0, 60.0, 60.0));
			b.UpdateLayout();
			RenderTargetBitmap r = new RenderTargetBitmap(60, 60, 96.0, 96.0, PixelFormats.Pbgra32);
			r.Render(b);
			byte[] p = new byte[60 * 60 * 4];
			r.CopyPixels(p, 240, 0);
			double weakest = 255.0;
			for (int row = 1; row < 30; row++)
			{
				double line = 0.0;
				for (int col = 0; col < 18; col++)
				{
					line = Math.Max(line, Light(row, col));
				}
				weakest = Math.Min(weakest, line - Light(row, 30));
			}
			return weakest;

			double Light(int row, int col)
			{
				int o = (row * 60 + col) * 4;
				return (p[o] + p[o + 1] + p[o + 2]) / 3.0;
			}
		}
	}

	// A press on the bar, away from the knob, moves the knob there and is already dragging it.
	private static (bool Ok, string Note) LookGrab(TaskbarWindow bar)
	{
		StackPanel both = new StackPanel { Width = 200.0 };
		Slider[] sliders =
		{
			new Slider { Minimum = 0.0, Maximum = 100.0, Value = 50.0, Height = 40.0, Style = (Style)bar.FindResource("MetroSlider") },
			new Slider { Minimum = 0.0, Maximum = 100.0, Value = 50.0, Height = 40.0, Style = (Style)Application.Current.FindResource("Metro81.Slider") }
		};
		foreach (Slider s in sliders)
		{
			both.Children.Add(s);
		}
		Window w = new Window { Left = -5000.0, Top = -5000.0, Width = 240.0, Height = 140.0, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Content = both };
		w.Show();
		w.UpdateLayout();
		List<string> notes = new List<string>();
		bool ok = true;
		foreach (Slider s in sliders)
		{
			s.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
			Thumb? thumb = (s.Template.FindName("PART_Track", s) as Track)?.Thumb;
			bool dragging = thumb?.IsDragging == true;
			thumb?.CancelDrag();
			ok &= dragging && s.Value != 50.0;
			notes.Add($"dragging={dragging} value={s.Value:0}");
		}
		w.Close();
		return (ok, string.Join(", ", notes));
	}
}
