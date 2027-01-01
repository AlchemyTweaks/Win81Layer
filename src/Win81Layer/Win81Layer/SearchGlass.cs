#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// The body of the search: a pane of glass with its shadow, of whatever size it has in this picture. It only draws; growing from
// a round button to the whole list measures and arranges nothing.
internal sealed class SearchGlass : FrameworkElement
{
	internal const double Reach = 44.0, Down = 14.0;   // how far the shadow goes, and how much lower than the pane it lies

	private Rect _card, _glassAt;

	private double _k = 1.0;

	private BitmapSource? _shade;

	private Brush[]? _parts;

	private double _madeFor;

	internal double Radius = 29.0;

	internal Brush Body = Brushes.Black;

	internal bool Dark = true;

	// What is behind the largest pane there can be, and where that one lies.
	internal ImageSource? Glass;

	internal Rect GlassAt;

	// The new glass of the macOS style: its numbers, and the continuous edge. Null: as before.
	private MacGlass? _fresh;

	private bool _madeFresh;

	// What lies behind the largest pane, in pixels of the screen. While the pane unfolds its edge is another one in every picture, so here
	// the glass is the soft picture alone, without the lens that a panel of one size has.
	internal void Take(System.Drawing.Rectangle at, Brush body, double scale)
	{
		if (!MacTokens.IsNew(SettingsStore.Peek()))
		{
			(_fresh, Glass) = (null, GlassBack.Behind(at, body));
			return;
		}
		GlassPane? pane = GlassBack.PaneBehind(at, body, 0.0, scale, soft: true);
		(_fresh, Glass) = (pane?.Glass ?? MacTokens.Now.GlassRegular, pane?.Soft());
	}

	private const double Field = 58.0, Strip = 48.0;

	// The pane in pieces, one below the other: while it unfolds the ones that are there already stay as they are, and only its foot is
	// drawn again. (Drawn as one it took more than 20 ms for every picture of the movement.)
	private readonly List<DrawingVisual> _bands = new List<DrawingVisual>();

	private int _whole;   // how many of them, from the top, have their final look

	protected override int VisualChildrenCount => _bands.Count;

	protected override Visual GetVisualChild(int i) => _bands[i];

	// still: it is not scaled (a scaled pane shows the lines between its pieces).
	internal void Draw(Rect card, double k, bool still)
	{
		// whole pixels of the screen: the edge stays sharp while it moves
		double Px(double v) => Math.Round(v * k) / k;
		double l = Px(card.Left), r = Px(card.Right), b = Px(card.Bottom), t = Px(card.Top);
		Rect at = new Rect(l, t, Math.Max(0.0, r - l), Math.Max(0.0, b - t));
		bool one = !still || Radius <= 0.0 || at.Height < Field + Radius || at.Width < 4.0;
		bool same = k == _k && GlassAt == _glassAt && ReferenceEquals(Glass, _glass) && at.X == _card.X && at.Y == _card.Y && at.Width == _card.Width;
		if (same && at.Height == _card.Height && one == _one)
		{
			return;
		}
		(_card, _k, _glassAt, _glass) = (at, k, GlassAt, Glass);
		if (!same || one != _one)
		{
			_whole = 0;
		}
		_one = one;
		if (at.Width < 4.0 || at.Height < 4.0)
		{
			Keep(0);
			return;
		}
		Brush body = Behind();
		if (one)
		{
			Band(0, null, body, true, true);
			Keep(1);
			return;
		}
		// the field, as many whole strips as fit, and the foot with what is left
		int strips = (int)Math.Floor((at.Height - Radius - Field) / Strip), n = 1 + strips;
		double Line(int i) => Px(at.Y + Field + i * Strip);
		_whole = Math.Min(_whole, n);
		for (; _whole < n; _whole++)
		{
			double from = _whole == 0 ? -1000.0 : Line(_whole - 1);
			Band(_whole, new Rect(-1000.0, from, 4000.0, Line(_whole) - from), body, _whole == 0, false);
		}
		Band(n, new Rect(-1000.0, Line(strips), 4000.0, 4000.0), body, false, true);
		Keep(n + 1);
	}

	private bool _one;

	private ImageSource? _glass;

	private void Keep(int n)
	{
		while (_bands.Count > n)
		{
			RemoveVisualChild(_bands[^1]);
			_bands.RemoveAt(_bands.Count - 1);
		}
	}

	private void Band(int i, Rect? part, Brush body, bool top, bool foot)
	{
		if (i == _bands.Count)
		{
			_bands.Add(new DrawingVisual());
			AddVisualChild(_bands[i]);
		}
		using DrawingContext dc = _bands[i].RenderOpen();
		if (part is Rect only)
		{
			dc.PushClip(new RectangleGeometry(only));
		}
		double r = Math.Min(Radius, Math.Min(_card.Width, _card.Height) * 0.5);
		if (Radius > 0.0)
		{
			Shade(dc);
		}
		if (_fresh != null && Radius > 0.0)
		{
			dc.DrawGeometry(body, null, Outline.Of(_card, r));
			GlassPane.Edge(dc, _card, r, Dark, _k, _fresh, top, foot);
			return;
		}
		dc.DrawRoundedRectangle(body, null, _card, r, r);
		Look.GlassEdge(dc, _card, r, Dark, top, foot);
	}

	private Brush Behind()
	{
		if (Glass == null || GlassAt.Width <= 0.0)
		{
			return Body;
		}
		double kx = Glass.Width / GlassAt.Width, ky = Glass.Height / GlassAt.Height;
		Rect view = new Rect((_card.X - GlassAt.X) * kx, (_card.Y - GlassAt.Y) * ky, _card.Width * kx, _card.Height * ky);
		view.Intersect(new Rect(0.5, 0.5, Math.Max(0.5, Glass.Width - 1.0), Math.Max(0.5, Glass.Height - 1.0)));
		if (view.IsEmpty)
		{
			return Body;
		}
		ImageBrush glass = new ImageBrush(Glass) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = view };
		glass.Freeze();
		return glass;
	}

	// One small soft picture in nine parts: the corners as they are, the sides drawn out.
	private void Shade(DrawingContext dc)
	{
		bool fresh = _fresh != null;
		if (_parts == null || _madeFor != _k || _madeFresh != fresh)
		{
			(_madeFor, _madeFresh) = (_k, fresh);
			// (new: that of every panel, as far as it goes: the window ends where the shadow before it ended)
			_shade = fresh ? Soft((int)Math.Round(Reach * _k), (int)Math.Round(Radius * _k), 0.386, (float)MacTokens.Now.ShadowPanel.Strength) : Soft((int)Math.Round(Reach * _k), (int)Math.Round(Radius * _k));
			_parts = new Brush[9];
			double n = _shade.PixelWidth, c = (n - 1.0) / 2.0;
			for (int i = 0; i < 9; i++)
			{
				double Of(int j) => j == 0 ? 0.0 : j == 1 ? c : c + 1.0;
				double Long(int j) => j == 1 ? 1.0 : c;
				ImageBrush b = new ImageBrush(_shade) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(Of(i % 3), Of(i / 3), Long(i % 3), Long(i / 3)) };
				b.Freeze();
				_parts[i] = b;
			}
		}
		double corner = (_shade!.PixelWidth - 1.0) / 2.0 / _k, reach = Math.Round(Reach * _k) / _k, down = Math.Round((fresh ? MacTokens.Now.ShadowPanel.Down : Down) * _k) / _k;
		Rect all = new Rect(_card.X - reach, _card.Y - reach + down, _card.Width + 2.0 * reach, _card.Height + 2.0 * reach);
		double cw = Math.Min(corner, all.Width * 0.5), ch = Math.Min(corner, all.Height * 0.5);
		for (int i = 0; i < 9; i++)
		{
			if (i == 4)
			{
				continue;   // (under the pane)
			}
			double x = i % 3 == 0 ? all.X : i % 3 == 1 ? all.X + cw : all.Right - cw, y = i / 3 == 0 ? all.Y : i / 3 == 1 ? all.Y + ch : all.Bottom - ch;
			double w = i % 3 == 1 ? all.Width - 2.0 * cw : cw, h = i / 3 == 1 ? all.Height - 2.0 * ch : ch;
			if (w > 0.0 && h > 0.0)
			{
				dc.DrawRectangle(_parts[i], null, new Rect(x, y, w, h));
			}
		}
	}

	// A round-cornered box, blurred: three running averages each way.
	private static BitmapSource Soft(int reach, int round, double sigma = 0.0, float strength = 0.62f)
	{
		// (three averages of n places blur as much as a bell of n / 2)
		int n = 2 * (reach + round) + 1, wide = sigma > 0.0 ? Math.Max(1, (int)Math.Round(sigma * reach - 0.5)) : Math.Max(1, reach / 3 - 1);
		float[] a = new float[n * n], b = new float[n * n];
		double middle = (n - 1) * 0.5;
		for (int y = 0; y < n; y++)
		{
			for (int x = 0; x < n; x++)
			{
				a[y * n + x] = (float)Math.Clamp(round + 0.5 - Math.Sqrt((x - middle) * (x - middle) + (y - middle) * (y - middle)), 0.0, 1.0);
			}
		}
		for (int pass = 0; pass < 6; pass++)
		{
			// along the rows, and turned on its side each time
			for (int y = 0; y < n; y++)
			{
				float sum = 0.0f;
				for (int x = -wide; x < n; x++)
				{
					sum += x + wide < n ? a[y * n + x + wide] : 0.0f;
					sum -= x - wide - 1 >= 0 ? a[y * n + x - wide - 1] : 0.0f;
					if (x >= 0)
					{
						b[x * n + y] = sum / (2 * wide + 1);
					}
				}
			}
			(a, b) = (b, a);
		}
		byte[] px = new byte[n * n * 4];
		for (int i = 0; i < a.Length; i++)
		{
			px[i * 4 + 3] = (byte)Math.Clamp(a[i] * strength * 255.0f + 0.5f, 0.0f, 255.0f);
		}
		BitmapSource made = BitmapSource.Create(n, n, 96.0, 96.0, PixelFormats.Pbgra32, null, px, n * 4);
		made.Freeze();
		return made;
	}
}
