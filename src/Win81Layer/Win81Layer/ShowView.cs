#nullable enable

using System;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

// Which part of the still picture is seen and how large. Two manners: it follows the mouse (zoom: the edge of the screen shows the
// edge of the picture, and what the mouse is on stays under it), or it stands still and only changes its size (while one draws).
// Everything in the window's own units; the picture is as large as the window at size 1.
internal sealed class ShowView
{
	internal const double Most = 16.0, Pace = 1.25;

	internal double W { get; private set; }

	internal double H { get; private set; }

	// (the size by its logarithm: from 1 to 2 takes as long as from 4 to 8)
	private readonly Spring _size = new Spring(0.0, 0.26, 1.0, 0.0008), _x = new Spring(0.0, 0.11, 1.0, 0.05), _y = new Spring(0.0, 0.11, 1.0, 0.05);

	private double _ox, _oy;        // where the picture's upper left corner lies, while it stands still

	private Point _under, _at;      // what stays under the mouse, and where that is

	internal bool Held { get; private set; }

	internal void Fits(double w, double h)
	{
		if (W > 0.0 && H > 0.0)
		{
			_x.Jump(_x.Value * w / W);
			_y.Jump(_y.Value * h / H);
			(_ox, _oy) = (_ox * w / W, _oy * h / H);
		}
		(W, H) = (w, h);
	}

	internal double Size => Math.Pow(2.0, _size.Value);

	internal double Wanted => Math.Pow(2.0, _size.Target);

	internal bool Resting => _size.Resting && (Held || _x.Resting && _y.Resting);

	internal Point Corner
	{
		get
		{
			double z = Size;
			return Held ? new Point(Within(_ox, W, z), Within(_oy, H, z)) : new Point(Within(_x.Value * (1.0 - z), W, z), Within(_y.Value * (1.0 - z), H, z));
		}
	}

	// (the picture always fills the window)
	private static double Within(double o, double room, double z) => Math.Clamp(o, Math.Min(0.0, room * (1.0 - z)), 0.0);

	internal Matrix Now
	{
		get
		{
			double z = Size;
			Point c = Corner;
			return new Matrix(z, 0.0, 0.0, z, c.X, c.Y);
		}
	}

	internal Point InPicture(Point p)
	{
		double z = Size;
		Point c = Corner;
		return new Point((p.X - c.X) / z, (p.Y - c.Y) / z);
	}

	internal Rect Seen
	{
		get
		{
			Point a = InPicture(default);
			return new Rect(a.X, a.Y, W / Size, H / Size);
		}
	}

	// The mouse is here.
	internal void Follow(Point p)
	{
		if (!Held)
		{
			(_x.Target, _y.Target) = (Math.Clamp(p.X, 0.0, W), Math.Clamp(p.Y, 0.0, H));
		}
	}

	internal void Begin(Point p)
	{
		_x.Jump(Math.Clamp(p.X, 0.0, W));
		_y.Jump(Math.Clamp(p.Y, 0.0, H));
	}

	// As live zoom showed it: this large, with its upper left corner here.
	internal void Continue(double size, Point corner)
	{
		_size.Jump(Math.Log2(Math.Clamp(size, 1.0, Most)));
		(_ox, _oy, Held) = (corner.X, corner.Y, true);
	}

	internal void By(double steps, Point p) => To(Wanted * Math.Pow(Pace, steps), p);

	internal void To(double size, Point p)
	{
		size = Math.Clamp(size, 1.0, Most);
		_size.Target = Math.Abs(size - 1.0) < 0.02 ? 0.0 : Math.Log2(size);
		if (Held)
		{
			(_under, _at) = (InPicture(p), p);
		}
	}

	// Another part of it, with the keys: in steps of an eighth of what is seen.
	internal void Pan(double x, double y)
	{
		if (Held)
		{
			Point c = Corner;
			double z = Size;
			(_ox, _oy) = (Within(c.X - x * W / 8.0, W, z), Within(c.Y - y * H / 8.0, H, z));
			(_under, _at) = (new Point((W / 2.0 - _ox) / z, (H / 2.0 - _oy) / z), new Point(W / 2.0, H / 2.0));
		}
		else if (Size > 1.001)
		{
			double k = 1.0 / (8.0 * (Size - 1.0));
			(_x.Target, _y.Target) = (Math.Clamp(_x.Target + x * W * k, 0.0, W), Math.Clamp(_y.Target + y * H * k, 0.0, H));
		}
	}

	internal void Hold()
	{
		if (!Held)
		{
			Point c = Corner;
			double z = Size;
			(_ox, _oy, Held) = (c.X, c.Y, true);
			_at = new Point(_x.Value, _y.Value);
			_under = new Point((_at.X - _ox) / z, (_at.Y - _oy) / z);
		}
	}

	// It follows the mouse again, from where it stands and without a jump.
	internal void Free(Point p)
	{
		if (Held)
		{
			double z = Size;
			Point c = Corner;
			Held = false;
			_x.Jump(z > 1.001 ? c.X / (1.0 - z) : p.X);
			_y.Jump(z > 1.001 ? c.Y / (1.0 - z) : p.Y);
			Follow(p);
		}
	}

	internal bool Step(double dt)
	{
		bool more = _size.Step(dt);
		if (Held)
		{
			if (more || _size.Resting)
			{
				double z = Size;
				(_ox, _oy) = (Within(_at.X - _under.X * z, W, z), Within(_at.Y - _under.Y * z, H, z));
			}
			return more;
		}
		bool x = _x.Step(dt), y = _y.Step(dt);
		return more | x | y;
	}

	internal void Arrive()
	{
		_size.Jump(_size.Target);
		_x.Jump(_x.Target);
		_y.Jump(_y.Target);
		Step(0.0);
	}
}
