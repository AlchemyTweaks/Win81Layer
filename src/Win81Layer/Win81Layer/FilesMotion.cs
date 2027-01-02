#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

// How files move. One that is pressed gives way under the finger, a folder opens out of its own icon and closes back into it, and
// when the order, the size or the number of files changes, each one glides from where it was to where it belongs. Only what is
// seen moves, and nothing waits for it: the list is in its new state from the first picture on.
internal sealed partial class FileList
{
	private bool Alive => Motion.AllowScale && IsVisible && !Look.Pal.HighContrast && _body.ActualHeight > 40.0;

	private bool Grid => _view is FileView.Icons or FileView.Tiles;

	internal bool Glides => Alive && Look.Kind is StyleKind.Mac or StyleKind.Windows11 || Fades;

	// With reduced motion, in the new design: everything is in its new place at once, and only what is new or gone fades.
	private bool Fades => Motion.Still && Motion.Enabled && IsVisible && !Look.Pal.HighContrast && _body.ActualHeight > 40.0;

	// ----- pressed, aimed at with something that is dragged, just chosen

	private readonly Dictionary<int, Spring> _sizes = new Dictionary<int, Spring>();

	private int _held = -1, _popped = -1;

	private readonly Spring _pop = new Spring(1.0, 0.18, 0.72, 0.01);

	private double SizeOf(int i) => _sizes.Count > 0 && _sizes.TryGetValue(i, out Spring? s) ? s.Value : 1.0;

	private double PopOf(int i) => i == _popped ? Math.Max(0.0, _pop.Value) : 1.0;

	private void Size(int i, double to)
	{
		if (i < 0 || !Look.Mac || !Grid || !Alive || to == 1.0 && !_sizes.ContainsKey(i))
		{
			return;
		}
		if (!_sizes.TryGetValue(i, out Spring? s))
		{
			_sizes[i] = s = new Spring(1.0, 0.22, 0.58, 0.002);
		}
		s.Go(to, to < 1.0 ? MacSprings.Of27.Press : MacSprings.Of27.Release);
		Frames.Run(Sizes);
	}

	private bool Sizes(double dt)
	{
		bool more = _pop.Step(dt);
		foreach ((int i, Spring s) in _sizes.ToArray())
		{
			if (s.Step(dt))
			{
				more = true;
			}
			else if (s.Target == 1.0)
			{
				_sizes.Remove(i);
			}
		}
		_body.InvalidateVisual();   // (only the piece it lies in is drawn again)
		return more && IsVisible;
	}

	private void Press(int i)
	{
		Size(_held, 1.0);
		Size(_held = i, MacTokens.NewNow ? 0.96 : 0.90);
	}

	private void Pop(int i)
	{
		if (Look.Mac && _view == FileView.Icons && Alive)
		{
			_popped = i;
			_pop.Jump(MacTokens.NewNow ? 0.0 : 0.35);
			_pop.Go(1.0, MacSprings.Of27.Control);
			Frames.Run(Sizes);
		}
	}

	// ----- at the end of the list it gives a little and comes back

	private readonly Spring _give = new Spring(0.0, 0.34, 0.9, 0.3);

	private void Give(double by)
	{
		if (Look.Mac && Alive && Most > 0.0)
		{
			_give.Go(0.0, MacSprings.Of27.Settle);
			_give.Speed = Math.Clamp(_give.Speed - by * 5.0, -520.0, 520.0);
			Frames.Run(Gives);
		}
	}

	private bool Gives(double dt)
	{
		bool more = _give.Step(dt) && IsVisible;
		if (!more)
		{
			_give.Jump(0.0);
		}
		_body.Place();
		return more;
	}

	// ----- from one place in the list to another

	// Speed: of one that is on its way already, in dots a second; Seen: how much there is of one that has only just come.
	private readonly record struct Was(FileEntry File, Rect At, Vector Speed = default, double Seen = 1.0);

	private sealed class Flyer : DrawingVisual
	{
		internal string Key = "";

		internal FileEntry File = null!;

		internal Rect From, To;

		internal int Way;   // 1 has just come, -1 goes away, 0 has only moved

		internal Vector Speed;   // it had already when it got this place to go to

		internal double Seen;    // and how much was to be seen of it
	}

	private readonly List<Flyer> _air = new List<Flyer>();

	private readonly Spring _fly = new Spring(1.0, 0.30, 0.88, 0.002);

	// In the new design one that gets another place while it is on its way goes on from where it is and as fast as it goes. All
	// share one spring, so what each has of its own, its speed, is carried by a second one: what becomes of a speed of 1.
	private readonly Spring _carry = new Spring(0.0, 0.30, 1.0, 0.0002);

	private readonly Spring _born = new Spring(1.0, 0.30, 1.0, 0.004);   // what has just come, or goes

	private bool _quiet;   // whoever measures now sees to the movement itself

	// What is seen now and where, in places of the window.
	private Dictionary<string, Was>? Places()
	{
		if (!Glides || Count == 0 || _bands.Length == 0)
		{
			return null;
		}
		Dictionary<string, Was> now = new Dictionary<string, Was>(StringComparer.OrdinalIgnoreCase);
		if (_air.Count > 0)
		{
			bool carries = MacTokens.NewNow;
			foreach (Flyer f in _air.Where(f => f.Way >= 0))
			{
				Rect r = Flown(f);
				r.Y -= _top;
				now[f.Key] = carries ? new Was(f.File, r, (f.To.TopLeft - f.From.TopLeft) * _fly.Speed + f.Speed * _carry.Speed, f.Way == 0 ? 1.0 : Shown(f)) : new Was(f.File, r);
			}
			return now;
		}
		foreach (int i in InView())
		{
			Rect r = RectOf(i);
			r.Y -= _top;
			now[KeyOf(Data.All[i])] = new Was(Data.All[i], r);
		}
		return now;
	}

	private IEnumerable<int> InView()
	{
		double top = _top, end = _top + _body.ActualHeight;
		foreach (Band b in _bands)
		{
			double y = b.Y + b.Head;
			if (y + b.H <= top || b.Y >= end || _cellH <= 0.0)
			{
				continue;
			}
			int first = Math.Max(0, (int)((top - y) / _cellH)) * _perRow, last = Math.Min(b.Count, ((int)((end - y) / _cellH) + 1) * _perRow);
			for (int n = first; n < last; n++)
			{
				if (b.From + n < Count)
				{
					yield return b.From + n;
				}
			}
		}
	}

	private static Rect Between(Flyer f, double t)
	{
		double h = Math.Max(1.0, f.From.Height + (f.To.Height - f.From.Height) * t);
		return new Rect(f.From.X + (f.To.X - f.From.X) * t, f.From.Y + (f.To.Y - f.From.Y) * t, Math.Max(1.0, f.From.Width + (f.To.Width - f.From.Width) * t), h);
	}

	private Rect Flown(Flyer f)
	{
		Rect r = Between(f, _fly.Value);
		r.Offset(f.Speed * _carry.Value);
		return r;
	}

	private double Shown(Flyer f) => Math.Clamp(f.Seen + (1.0 - f.Seen) * _born.Value, 0.0, 1.0);

	private void Fly(Dictionary<string, Was>? was)
	{
		if (was == null || !Glides || Count > 0 && _bands.Length == 0)
		{
			Land();
			return;
		}
		List<Flyer> air = new List<Flyer>();
		HashSet<string>? all = null;
		bool other = false;
		foreach (int i in InView())
		{
			FileEntry e = Data.All[i];
			string key = KeyOf(e);
			Flyer f = new Flyer { Key = key, File = e, From = RectOf(i), To = RectOf(i) };
			if (was.Remove(key, out Was old))
			{
				f.From = new Rect(old.At.X, old.At.Y + _top, old.At.Width, old.At.Height);
				(f.Speed, f.Seen, f.Way) = (old.Speed, old.Seen, old.Seen < 1.0 ? 1 : 0);
				other |= Math.Abs(f.From.X - f.To.X) > 1.0 || Math.Abs(f.From.Y - f.To.Y) > 1.0 || f.Way == 1;
			}
			else
			{
				f.Way = 1;
				other = true;
			}
			air.Add(f);
		}
		foreach ((string key, Was old) in was)
		{
			all ??= new HashSet<string>(Data.All.Select(KeyOf), StringComparer.OrdinalIgnoreCase);
			other |= !all.Contains(key);
			Rect r = new Rect(old.At.X, old.At.Y + _top, old.At.Width, old.At.Height);
			air.Add(new Flyer { Key = key, File = old.File, From = r, To = r, Way = -1 });
		}
		Land();
		if (!other || air.Count == 0 || air.Count > 320)
		{
			return;
		}
		Pictures.Begin();
		bool front = Front;
		Dictionary<string, int> at = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		foreach (int i in InView())
		{
			at[KeyOf(Data.All[i])] = i;
		}
		foreach (Flyer f in air)
		{
			// (one that goes away belongs to no place any more)
			int i = f.Way < 0 ? -2 : at[f.Key];
			bool on = f.Way >= 0 && _picked.Contains(f.Key);
			using DrawingContext dc = f.RenderOpen();
			Rect r = new Rect(0.0, 0.0, _cellW, _cellH);
			switch (_view)
			{
			case FileView.Icons:
				PaintIcon(dc, f.File, r, on, front, Faint(f.File), i);
				break;
			case FileView.Tiles:
				PaintTile(dc, f.File, r, on, front, Faint(f.File), i);
				break;
			default:
				PaintRow(dc, default, f.File, r, on, front, Faint(f.File), i, i < 0 ? 0 : i - _bands.First(b => i < b.From + b.Count).From);
				break;
			}
		}
		_air.AddRange(air);
		_body.Up(true);
		_fly.Jump(0.0);
		_fly.Go(1.0, MacSprings.Of27.Move);
		if (MacTokens.NewNow)
		{
			_carry.Jump(0.0);
			_born.Jump(air.Exists(f => f.Way != 0) ? 0.0 : 1.0);
			if (Motion.Still)
			{
				_fly.Jump(1.0);
				_born.Fade(1.0, MacSprings.Of27.FadeIn);
			}
			else
			{
				_born.To(1.0, MacSprings.Of27.Control);
				if (air.Exists(f => f.Speed != default))
				{
					_carry.To(0.0, MacSprings.Of27.Move);
					_carry.Speed = 1.0;
				}
			}
		}
		Air();
		Frames.Run(Flies);
	}

	// The width of the window goes on changing while they are on their way.
	private void Aim()
	{
		foreach (Flyer f in _air)
		{
			int i = f.Way < 0 ? -1 : Array.IndexOf(Data.All, f.File);
			if (i >= 0)
			{
				f.To = RectOf(i);
			}
		}
	}

	private bool Flies(double dt)
	{
		if (_air.Count == 0)
		{
			return false;
		}
		if (!(_fly.Step(dt) | _carry.Step(dt) | _born.Step(dt)) || !IsVisible)
		{
			Land();
			return false;
		}
		Air();
		return true;
	}

	private void Air()
	{
		double t = _fly.Value, shown = Math.Clamp(t, 0.0, 1.0);
		bool fresh = MacTokens.NewNow;
		foreach (Flyer f in _air)
		{
			Rect r = Flown(f);
			double k = f.Way == 0 ? r.Height / _cellH : f.Way > 0 ? 0.7 + 0.3 * t : 1.0 - 0.35 * t;
			f.Opacity = f.Way == 0 ? 1.0 : f.Way > 0 ? shown : Math.Max(0.0, 1.0 - 1.6 * shown);
			if (fresh && f.Way != 0)
			{
				double come = f.Seen + (1.0 - f.Seen) * _born.Value;
				k = Motion.Still ? 1.0 : f.Way > 0 ? 0.80 + 0.20 * come : 1.0 - 0.20 * Math.Min(1.0, _born.Value);
				f.Opacity = f.Way > 0 ? Shown(f) : Math.Clamp(1.0 - 1.6 * _born.Value, 0.0, 1.0);
			}
			if (Math.Abs(k - 1.0) < 0.001)
			{
				f.Transform = null;
				f.Offset = new Vector(Math.Round(r.X * _dpi) / _dpi, Math.Round(r.Y * _dpi) / _dpi);
			}
			else
			{
				// about the middle of its place
				MatrixTransform m = new MatrixTransform(k, 0.0, 0.0, k, r.X + r.Width / 2.0 - k * _cellW / 2.0, r.Y + r.Height / 2.0 - k * _cellH / 2.0);
				m.Freeze();
				f.Offset = default;
				f.Transform = m;
			}
		}
	}

	private void Land()
	{
		if (_air.Count > 0)
		{
			_air.Clear();
			_fly.Jump(1.0);
			_carry.Jump(0.0);
			_born.Jump(1.0);
			_body.Up(false);
		}
	}

	internal int QaInAir => _air.Count;

	internal IEnumerable<(string Key, Rect From, Rect To, int Way, Rect Now)> QaAir() => _air.Select(f => (f.Key, f.From, f.To, f.Way, Flown(f)));

	internal double QaPlace(FileEntry e) => _air.Find(f => ReferenceEquals(f.File, e)) is Flyer f ? Flown(f).Y : RectOf(Array.IndexOf(Data.All, e)).Y;

	internal void QaFlight(double t)
	{
		Frames.Stop(Flies);
		_fly.Value = _born.Value = t;
		Air();
	}

	internal void QaPress(int i) => Press(i);

	internal void QaOpen(int i)
	{
		Hit(i);
		Opened?.Invoke(Data.All[i], false);
	}

	internal double QaSizeOf(int i) => SizeOf(i);

	// ----- a folder that comes: out of its icon when it is opened, back into it on the way out, and otherwise from the side it lies on.
	// It can be used from the first picture on.

	private readonly Spring _come = new Spring(0.0, 0.17, 1.0, 0.006), _open = new Spring(0.0, 0.27, 1.0, 0.004);

	private double _comeFrom;

	private TranslateTransform? _move;

	private ScaleTransform? _zoom;

	private Point _hit;         // the middle of what was opened, and when

	private long _hitAt = long.MinValue / 2;

	private void Hit(int i)
	{
		Rect r = RectOf(i);
		_hit = new Point(r.X + r.Width / 2.0, r.Y - _top + (_view == FileView.Icons ? 6.0 + _icon / 2.0 : r.Height / 2.0));
		_hitAt = Environment.TickCount64;
	}

	internal void Come(int from)
	{
		if (!Motion.Enabled || !IsVisible || Window.GetWindow(this)?.WindowState == WindowState.Minimized)
		{
			return;
		}
		Land();
		Point? middle = null;
		if (from != 0 && Alive && Look.Mac && Window.GetWindow(this) is Window w && RenderDevice.OnCard(w))   // (the processor would be too slow for it)
		{
			if (from > 0 && Environment.TickCount64 - _hitAt < 1500L)
			{
				middle = _hit;
			}
			else if (from < 0 && Grid && _focus >= 0 && _focus < Count)
			{
				Hit(_focus);   // (the folder it comes out of is the chosen one)
				middle = _hit;
			}
		}
		_hitAt = long.MinValue / 2;
		if (MacTokens.NewNow)
		{
			if (Motion.Still)
			{
				_comeFrom = 0.0;
				_body.RenderTransform = _move ??= new TranslateTransform();
				_come.Jump(1.0);
				_come.Fade(0.0, MacSprings.Of27.FadeIn);
				Coming();
				Frames.Run(Comes);
				return;
			}
			if (!(ReferenceEquals(_body.RenderTransform, _zoom) && _zoom != null ? _open : _come).Resting)
			{
				return;   // (one that is still coming is taken over by the next: it goes on from where it is)
			}
		}
		_come.Jump(1.0);
		_open.Jump(1.0);
		_come.Go(0.0, MacSprings.Of27.Move);
		_open.Go(0.0, MacSprings.Of27.Move);
		if (middle is Point p)
		{
			_zoom ??= new ScaleTransform();
			(_zoom.CenterX, _zoom.CenterY) = (Math.Clamp(p.X, 0.0, _body.ActualWidth), Math.Clamp(p.Y, 0.0, _body.ActualHeight));
			_comeFrom = from > 0 ? -0.16 : 0.10;
			_body.RenderTransform = _zoom;
		}
		else
		{
			_comeFrom = from * (Look.Kind == StyleKind.Mac ? 26.0 : 16.0);
			_body.RenderTransform = _move ??= new TranslateTransform();
		}
		Coming();
		Frames.Run(Comes);
	}

	private bool Comes(double dt)
	{
		bool zoom = ReferenceEquals(_body.RenderTransform, _zoom) && _zoom != null, more = (zoom ? _open : _come).Step(dt) && IsVisible;
		if (more)
		{
			Coming();
		}
		else
		{
			_come.Jump(0.0);
			_open.Jump(0.0);
			_body.RenderTransform = null;
			_body.Opacity = 1.0;
		}
		return more;
	}

	private void Coming()
	{
		if (_zoom != null && ReferenceEquals(_body.RenderTransform, _zoom))
		{
			_zoom.ScaleX = _zoom.ScaleY = 1.0 + _open.Value * _comeFrom;
			_body.Opacity = Math.Clamp(1.0 - 1.15 * _open.Value * _open.Value, 0.0, 1.0);
			return;
		}
		_move!.X = Math.Round(_come.Value * _comeFrom);   // (whole pixels: letters stay sharp on the way)
		_body.Opacity = 1.0 - 0.6 * _come.Value;
	}

	internal bool QaRests => _come.Resting && _open.Resting && _air.Count == 0 && _sizes.Count == 0 && _give.Resting && _body.RenderTransform is null or MatrixTransform && _body.Opacity == 1.0;
}
