#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace Win81Layer;

// The large number: as large as it fits, with every digit as wide as any other, and words when there is none. A digit that stays
// moves over, one that is new slides in; the whole grows when it is the result, and shakes its head when there is none.
internal sealed class CalcFigure : FrameworkElement
{
	// One sign of the number. At: how far its left edge is from the right end of the number.
	private struct Mark
	{
		internal char Sign;

		internal double At, From;

		internal int New;   // 0: it was there, 1: written behind the others, 2: another one in its place

		internal double Speed;   // (the new design) it had when it got this place to go to, in dots a second
	}

	private readonly CalcPaint _paint;

	private string _text = "0";

	private bool _words, _done = true;

	private Mark[] _marks = Array.Empty<Mark>();

	private double _size, _laidW, _laidH, _laidDpi;

	private readonly Dictionary<char, OneLine> _drawn = new Dictionary<char, OneLine>();

	private OneLine? _line;   // words

	private Spring? _move, _grow, _shake, _clear, _carry;   // _carry: what becomes of a speed of 1 (see the same in FileList)

	internal CalcFigure(CalcPaint paint)
	{
		_paint = paint;
		SnapsToDevicePixels = true;
		AutomationProperties.SetName(this, "0");
		AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

	internal string Text => _text;

	internal bool Words => _words;

	internal double QaSize => _words ? _wordSize : _size;

	internal bool QaMoves => _move is { Resting: false } || _grow is { Resting: false } || _shake is { Resting: false } || _clear is { Resting: false };

	internal double QaFirst => _marks.Length == 0 ? 0.0 : (_marks[0].From + (_marks[0].At - _marks[0].From) * (_move?.Value ?? 1.0) + _marks[0].Speed * (_carry?.Value ?? 0.0)) * (_grow?.Value ?? 1.0);

	internal double QaShake => _shake?.Value ?? 0.0;

	internal double QaGrow => _grow?.Value ?? 1.0;

	internal double RoomUnder;   // what stays free under the line of the number

	private double _wordSize;

	// done: it is the result, not something on its way to one.
	internal void Show(string text, bool words, bool done)
	{
		if ((text, words, done) == (_text, _words, _done))
		{
			return;
		}
		bool finished = done && !_done && !words, same = text == _text && words == _words;
		double was = _size;
		Mark[] before = _marks;
		double at = _move?.Value ?? 1.0, goes = _move?.Speed ?? 0.0, carried = _carry?.Value ?? 0.0, slows = _carry?.Speed ?? 0.0, grown = _grow?.Value ?? 1.0;
		bool alive = Motion.Enabled && IsVisible && _laidW > 0.0;
		(_text, _words, _done) = (text, words, done);
		AutomationProperties.SetName(this, text);
		Lay(force: true);
		if (!alive)
		{
			Still();
		}
		else if (!words)
		{
			double k = was > 0.0 && _size > 0.0 ? was / _size : 1.0;
			if (!same)
			{
				Pair(before, _marks, at, k, goes, carried, slows);
				_move ??= new Spring(1.0, 0.19, 1.0, 0.004);
				_move.Jump(0.0);
				_move.Go(1.0, MacSprings.Of27.Move);
				if (MacTokens.NewNow)
				{
					_carry ??= new Spring(0.0, 0.30, 1.0, 0.0002);
					_carry.Jump(0.0);
					if (Array.Exists(_marks, m => m.Speed != 0.0))
					{
						_carry.To(0.0, MacSprings.Of27.Move);
						_carry.Speed = 1.0;
					}
				}
			}
			if (Math.Abs(k * grown - 1.0) > 0.004)
			{
				_grow ??= new Spring(1.0, 0.30, finished ? 0.66 : 0.9, 0.0015);
				_grow.Value = k * grown;
				_grow.Go(1.0, MacSprings.Of27.Control);
			}
			_clear ??= new Spring(1.0, 0.24, 1.0, 0.01);
			_clear.Target = done ? 1.0 : Typing;
			if (!finished && done)
			{
				_clear.Jump(1.0);
			}
			Frames.Run(Moves);
		}
		if (done && (finished || words) && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
		{
			UIElementAutomationPeer.FromElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
		}
		InvalidateVisual();
	}

	private const double Typing = 0.86;   // (how clear the number is while it is still being typed)

	// There is no answer: a short shake, as somebody does with the head.
	internal void Shake()
	{
		if (!Motion.Enabled || !IsVisible)
		{
			return;
		}
		_shake ??= new Spring(0.0, 0.115, 0.17, 0.25);
		_shake.Go(0.0, MacSprings.Of27.Refuse);
		_shake.Speed = MacTokens.NewNow ? 6.0 * 2.0 * Math.PI / (MacSprings.Of27.Refuse.Time * Spring.Pace) * 1.39 : 430.0;   // (6 dots to the side, as in the search)
		Frames.Run(Moves);
	}

	private void Still()
	{
		_move?.Jump(1.0);
		_grow?.Jump(1.0);
		_shake?.Jump(0.0);
		_carry?.Jump(0.0);
		_clear?.Jump(_done ? 1.0 : Typing);
	}

	private bool Moves(double dt)
	{
		bool more = false;
		foreach (Spring? s in new[] { _move, _grow, _shake, _clear, _carry })
		{
			more |= s?.Step(dt) ?? false;
		}
		if (!IsVisible)
		{
			Still();
			more = false;
		}
		InvalidateVisual();
		return more;
	}

	private static bool Digit(char c) => c is >= '0' and <= '9' or >= 'A' and <= 'F';

	// Which signs of the new number are old ones: from the front as far as the digits are the same, then from the end. The signs between
	// the thousands come and go with them.
	private static void Pair(Mark[] old, Mark[] now, double t, double k, double goes, double carried, double slows)
	{
		for (int n = 0; n < now.Length; n++)
		{
			(now[n].New, now[n].From) = (2, now[n].At);
		}
		double Was(in Mark m) => (m.From + (m.At - m.From) * t + m.Speed * carried) * k;
		double Went(in Mark m) => MacTokens.NewNow ? ((m.At - m.From) * goes + m.Speed * slows) * k : 0.0;
		int i = 0, j = 0;
		while (true)
		{
			while (i < old.Length && Group(old, i))
			{
				i++;
			}
			while (j < now.Length && Group(now, j))
			{
				j++;
			}
			if (i >= old.Length || j >= now.Length || old[i].Sign != now[j].Sign)
			{
				break;
			}
			(now[j].New, now[j].From, now[j].Speed) = (0, Was(old[i]), Went(old[i]));
			i++;
			j++;
		}
		bool behind = i >= old.Length || (old.Length == 1 && old[0].Sign == '0');
		int front = j, a = old.Length - 1, b = now.Length - 1;
		while (a >= i && b >= front && !behind)
		{
			if (old[a].Sign != now[b].Sign)
			{
				break;
			}
			(now[b].New, now[b].From, now[b].Speed) = (0, Was(old[a]), Went(old[a]));
			a--;
			b--;
		}
		for (int n = front; n < now.Length && behind; n++)
		{
			now[n].New = 1;
		}

		static bool Group(Mark[] all, int i) => !Digit(all[i].Sign) && i > 0 && i < all.Length - 1 && all[i].Sign is ',' or '.' or ' ' or '\u00A0' or '\u202F' or '\'' or '\u2019';
	}

	private OneLine Glyph(char c, double size, double dpi)
	{
		if (!_drawn.TryGetValue(c, out OneLine? l))
		{
			_drawn[c] = l = new OneLine(c.ToString(), _paint.Number, size, _paint.L.Ink, dpi);
		}
		return l;
	}

	protected override Size MeasureOverride(Size room) => new Size(double.IsInfinity(room.Width) ? 0.0 : room.Width, double.IsInfinity(room.Height) ? 56.0 : room.Height);

	// The size that fits, and where each sign stands.
	private void Lay(bool force = false)
	{
		double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		if (w < 10.0 || h < 10.0 || (!force && (w, h, dpi) == (_laidW, _laidH, _laidDpi)))
		{
			return;
		}
		if (dpi != _laidDpi)
		{
			_drawn.Clear();
			_size = 0.0;
		}
		(_laidW, _laidH, _laidDpi) = (w, h, dpi);
		if (_words)
		{
			_wordSize = Math.Round(Math.Clamp(h * 0.33, 15.0, 32.0));
			_line = CalcPaint.Fit(_text, _paint.Word, _wordSize, _paint.L.Ink2, dpi, w, 11.0);
			_marks = Array.Empty<Mark>();
			return;
		}
		_line = null;
		// (the live result is a little smaller than the one that stands)
		double full = Math.Round(Math.Min(h * 0.86, 150.0)), size = _done ? full : Math.Round(full * 0.84);
		double wide = Wide(size);
		while (wide > w && size > 9.0)
		{
			size = Math.Max(9.0, Math.Min(size - 1.0, Math.Floor(size * w / wide)));
			wide = Wide(size);
		}
		_marks = new Mark[_text.Length];
		double digit = Cell(size), x = 0.0;
		for (int i = _text.Length - 1; i >= 0; i--)
		{
			char c = _text[i];
			x += char.IsAsciiDigit(c) ? digit : Glyph(c, size, dpi).Width;
			_marks[i] = new Mark { Sign = c, At = x, From = x };
		}

		double Wide(double s)
		{
			if (s != _size)
			{
				_drawn.Clear();
				_size = s;
			}
			double cell = Cell(s), all = 0.0;
			foreach (char c in _text)
			{
				all += char.IsAsciiDigit(c) ? cell : Glyph(c, s, dpi).Width;
			}
			return all;
		}

		// as wide as the widest digit
		double Cell(double s) => Math.Max(Glyph('0', s, dpi).Width, Glyph('4', s, dpi).Width);
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
		if (w < 10.0 || h < 10.0)
		{
			return;
		}
		Lay();
		double dpi = _laidDpi, shake = _shake?.Value ?? 0.0;
		if (shake != 0.0)
		{
			dc.PushTransform(new TranslateTransform(shake, 0.0));
		}
		if (_words)
		{
			_line?.Draw(dc, Math.Max(0.0, Math.Round((w - _line.Width) * dpi) / dpi), Math.Round((h - RoomUnder - _line.Height) * 0.72 * dpi) / dpi);
		}
		else
		{
			double foot = h - Math.Max(RoomUnder, Math.Round(h * 0.16)), t = _move?.Value ?? 1.0, grow = _grow?.Value ?? 1.0, clear = _clear?.Value ?? (_done ? 1.0 : Typing), carried = _carry?.Value ?? 0.0, y = Math.Round((foot - _paint.NumberFoot * _size) * dpi) / dpi, cell = 0.0;
			if (grow != 1.0)
			{
				dc.PushTransform(new ScaleTransform(grow, grow, w, foot));
			}
			if (clear < 0.995)
			{
				dc.PushOpacity(Math.Max(0.0, clear));
			}
			cell = Glyph('0', _size, dpi).Width;
			cell = Math.Max(cell, Glyph('4', _size, dpi).Width);
			foreach (Mark m in _marks)
			{
				OneLine g = Glyph(m.Sign, _size, dpi);
				double x = w - (m.From + (m.At - m.From) * t + m.Speed * carried) + (char.IsAsciiDigit(m.Sign) ? (cell - g.Width) / 2.0 : 0.0), up = 0.0, seen = 1.0;
				if (m.New != 0 && t < 1.0)
				{
					seen = Math.Clamp(t, 0.0, 1.0);
					(x, up) = m.New == 1 ? (x + (1.0 - t) * _size * 0.22, 0.0) : (x, (1.0 - t) * _size * 0.15);
					dc.PushOpacity(seen);
				}
				g.Draw(dc, t < 1.0 || grow != 1.0 || carried != 0.0 ? x : Math.Round(x * dpi) / dpi, y + up);
				if (m.New != 0 && t < 1.0)
				{
					dc.Pop();
				}
			}
			if (clear < 0.995)
			{
				dc.Pop();
			}
			if (grow != 1.0)
			{
				dc.Pop();
			}
		}
		if (shake != 0.0)
		{
			dc.Pop();
		}
	}
}

// A word that says for a moment that something was done: it stands where the typed line stands, and that one steps back meanwhile.
internal sealed class CalcSaid : FrameworkElement
{
	private readonly CalcPaint _paint;

	private readonly UIElement _instead;

	private readonly string _word;

	private readonly Spring _seen = new Spring(0.0, 0.20, 1.0, 0.01);

	private readonly System.Windows.Threading.DispatcherTimer _until;

	internal CalcSaid(CalcPaint paint, UIElement instead, string word)
	{
		(_paint, _instead, _word) = (paint, instead, word);
		(Opacity, IsHitTestVisible, SnapsToDevicePixels) = (0.0, false, true);
		AutomationProperties.SetName(this, word);
		_until = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(950.0) };
		_until.Tick += delegate
		{
			_until.Stop();
			To(0.0);
		};
	}

	internal void Say()
	{
		_until.Stop();
		_until.Start();
		To(1.0);
	}

	internal void Stop() => _until.Stop();

	internal bool Middle;   // in the middle, and not at the right

	internal bool Says => _seen.Target > 0.5;

	private void To(double seen)
	{
		_seen.Target = seen;
		if (Motion.Enabled)
		{
			Frames.Run(Moves);
			return;
		}
		_seen.Jump(seen);
		Set();
	}

	private bool Moves(double dt)
	{
		bool more = _seen.Step(dt) && IsVisible;
		if (!more)
		{
			_seen.Jump(_seen.Target);
		}
		Set();
		return more;
	}

	// (one after the other: both at once in the same place would be read as neither)
	private void Set() => (Opacity, _instead.Opacity) = (Math.Clamp(2.0 * _seen.Value - 1.0, 0.0, 1.0), Math.Clamp(1.0 - 2.0 * _seen.Value, 0.0, 1.0));

	protected override Size MeasureOverride(Size room) => room;

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, size = Math.Round(Math.Clamp(h * 0.50, 12.0, 20.0));
		OneLine word = new OneLine(_word, _paint.Word, size, _paint.AccentInk, dpi), sign = new OneLine("\uE73E", _paint.L.Signs, Math.Round(size * 0.86), _paint.AccentInk, dpi);
		double x = Math.Round(Middle ? (w - word.Width + sign.Width + 6.0) / 2.0 : w - word.Width);
		word.Draw(dc, x, Math.Round((h - word.Height) / 2.0));
		sign.Draw(dc, x - sign.Width - 6.0, Math.Round((h - sign.Height) / 2.0) + 1.0);
	}
}
