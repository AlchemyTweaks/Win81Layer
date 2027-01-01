#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// Bytes that can be typed into, as numbers or as letters. Typing writes over what is there and goes on behind the end; Insert makes
// room instead. Only the lines on the screen are drawn, so a few megabytes are no matter.
internal sealed class RegHex : Grid
{
	private const int PerLine = 16;

	private const double LineH = 22.0;

	private readonly FilesLook _look;

	private readonly Board _board;

	private readonly ScrollBar _down;

	private readonly Typeface _mono = new Typeface(new FontFamily("Cascadia Mono, Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

	private byte[] _data = new byte[256];

	private int _length, _at, _from;      // the caret, and the other end of what is marked

	private bool _half, _letters, _insert;   // _half: the second digit is next

	private readonly List<(byte[] Data, int At)> _before = new List<(byte[], int)>(), _after = new List<(byte[], int)>();

	internal Action? Changed;

	internal Action<string>? CopyTo;     // (so that a test never touches the clipboard)

	internal Func<string>? PasteFrom;

	internal RegHex(FilesLook look)
	{
		_look = look;
		_board = new Board(this);
		_down = Sheet.Bar(true);
		(_down.SmallChange, ClipToBounds) = (1.0, true);
		_down.ValueChanged += delegate { _board.InvalidateVisual(); };
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		Children.Add(_board);
		Children.Add(_down);
		_board.SizeChanged += delegate { Measure(); };
	}

	internal byte[] Data
	{
		get => _data.AsSpan(0, _length).ToArray();
		set
		{
			_data = new byte[Math.Max(256, value.Length * 2)];
			value.CopyTo(_data, 0);
			(_length, _at, _from, _half) = (value.Length, 0, 0, false);
			_before.Clear();
			_after.Clear();
			Measure();
		}
	}

	internal int Length => _length;

	internal UIElement Keys => _board;

	internal string Where => "At " + _at.ToString("x4") + " (" + _at + ")" + (_from != _at ? ", " + RegText.Many(Math.Abs(_at - _from), "byte", "bytes") + " marked" : "") + (_insert ? ", making room" : "");

	private int Rows => _length / PerLine + 1;

	private double Shown => Math.Max(1.0, Math.Floor(_board.ActualHeight / LineH));

	private void Measure()
	{
		double most = Math.Max(0.0, Rows - Shown);
		(_down.Maximum, _down.ViewportSize, _down.LargeChange) = (most, Shown, Math.Max(1.0, Shown - 1.0));
		_down.Value = Math.Min(_down.Value, most);
		_down.Visibility = most > 0.0 ? Visibility.Visible : Visibility.Collapsed;
		_board.InvalidateVisual();
	}

	private void Go(int to, bool mark)
	{
		_at = Math.Clamp(to, 0, _length);
		_from = mark ? _from : _at;
		_half = false;
		int row = _at / PerLine;
		if (row < _down.Value)
		{
			_down.Value = row;
		}
		else if (row >= _down.Value + Shown)
		{
			_down.Value = row - Shown + 1.0;
		}
		_board.InvalidateVisual();
		Changed?.Invoke();
	}

	private void Remember()
	{
		if (_before.Count >= (_length > 262144 ? 12 : 400))
		{
			_before.RemoveAt(0);
		}
		_before.Add((Data, _at));
		_after.Clear();
	}

	// Takes the bytes from..to out and puts these in their place.
	private void Replace(int from, int to, ReadOnlySpan<byte> with)
	{
		byte[] tail = _data.AsSpan(to, _length - to).ToArray();
		int length = from + with.Length + tail.Length;
		if (length > _data.Length)
		{
			Array.Resize(ref _data, length * 2);
		}
		with.CopyTo(_data.AsSpan(from));
		tail.CopyTo(_data, from + with.Length);
		_length = length;
		Measure();
	}

	internal void Type(string text)
	{
		foreach (char c in text)
		{
			if (_letters)
			{
				if (c >= ' ' && c < 256)
				{
					Remember();
					Put((byte)c);
					Go(_at + 1, false);
				}
				continue;
			}
			if (!Uri.IsHexDigit(c))
			{
				continue;
			}
			int digit = Convert.ToInt32(c.ToString(), 16);
			if (_half)
			{
				_data[_at] = (byte)(_data[_at] & 0xF0 | digit);
				Go(_at + 1, false);
			}
			else
			{
				Remember();
				Put((byte)(digit << 4 | (_insert || _from != _at || _at >= _length ? 0 : _data[_at] & 15)));
				_half = true;
				_board.InvalidateVisual();
				Changed?.Invoke();
			}
		}
	}

	private void Put(byte b)
	{
		int first = Math.Min(_at, _from), last = Math.Max(_at, _from);
		if (first == last)
		{
			last = _insert || _at >= _length ? first : first + 1;
		}
		Replace(first, last, new[] { b });
		_at = _from = first;
	}

	internal void Paste(string text)
	{
		byte[]? bytes = _letters ? System.Text.Encoding.Latin1.GetBytes(text) : RegText.Bytes(text);
		if (bytes is { Length: > 0 })
		{
			Remember();
			int first = Math.Min(_at, _from), last = Math.Max(_at, _from);
			Replace(first, first == last && !_insert ? Math.Min(_length, first + bytes.Length) : last, bytes);
			Go(first + bytes.Length, false);
		}
	}

	internal bool Key_(Key key, bool ctrl, bool shift)
	{
		int page = (int)Shown * PerLine;
		switch (key)
		{
		case Key.Left: Go(_at - 1, shift); return true;
		case Key.Right: Go(_at + 1, shift); return true;
		case Key.Up: Go(_at - PerLine < 0 ? _at : _at - PerLine, shift); return true;
		case Key.Down: Go(_at + PerLine, shift); return true;
		case Key.PageUp: Go(_at - page, shift); return true;
		case Key.PageDown: Go(_at + page, shift); return true;
		case Key.Home: Go(ctrl ? 0 : _at - _at % PerLine, shift); return true;
		case Key.End: Go(ctrl ? _length : Math.Min(_length, _at - _at % PerLine + PerLine - 1), shift); return true;
		case Key.Insert when !ctrl && !shift:
			_insert = !_insert;
			_board.InvalidateVisual();
			Changed?.Invoke();
			return true;
		case Key.Delete or Key.Back:
			int first = Math.Min(_at, _from), last = Math.Max(_at, _from);
			if (first == last)
			{
				(first, last) = key == Key.Back ? (first - 1, first) : (first, first + 1);
			}
			if (first >= 0 && last <= _length)
			{
				Remember();
				Replace(first, last, default);
				Go(first, false);
			}
			return true;
		case Key.Z or Key.Y when ctrl:
			(List<(byte[] Data, int At)> off, List<(byte[] Data, int At)> on) = key == Key.Z ? (_before, _after) : (_after, _before);
			if (off.Count > 0)
			{
				on.Add((Data, _at));
				(byte[] data, int at) = off[^1];
				off.RemoveAt(off.Count - 1);
				Replace(0, _length, data);
				Go(at, false);
			}
			return true;
		case Key.A when ctrl:
			_from = 0;
			Go(_length, true);
			return true;
		case Key.C or Key.X when ctrl:
			if (_from != _at)
			{
				int a = Math.Min(_at, _from), b = Math.Max(_at, _from);
				string text = _letters ? System.Text.Encoding.Latin1.GetString(_data, a, b - a) : RegText.Hex(_data.AsSpan(a, b - a));
				CopyTo?.Invoke(text);
				if (key == Key.X)
				{
					Key_(Key.Delete, false, false);
				}
			}
			return true;
		case Key.V when ctrl:
			Paste(PasteFrom?.Invoke() ?? "");
			return true;
		}
		return false;
	}

	private sealed class Board : FrameworkElement
	{
		private readonly RegHex _h;

		private readonly Dictionary<(string, int), OneLine> _lines = new Dictionary<(string, int), OneLine>();

		private double _letter;

		internal Board(RegHex h)
		{
			_h = h;
			(Focusable, ClipToBounds, FocusVisualStyle, Cursor) = (true, true, null, Cursors.IBeam);
			AutomationProperties.SetName(this, "Bytes");
			IsKeyboardFocusedChanged += delegate { InvalidateVisual(); };
		}

		protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

		private OneLine Line(string s, int ink, Brush b)
		{
			if (!_lines.TryGetValue((s, ink), out OneLine? l))
			{
				if (_lines.Count > 2000)
				{
					_lines.Clear();
				}
				_lines[(s, ink)] = l = new OneLine(s, _h._mono, 13.0, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);
			}
			return l;
		}

		private double Cell => _letter * 3.0;

		private double Left => 12.0 + _letter * 10.0;   // where the bytes begin

		private double Words => Left + Cell * PerLine + _letter * 2.5;

		// (a little room in the middle of a line, as everybody has it)
		private double X(int i) => Left + i * Cell + (i >= 8 ? _letter : 0.0);

		protected override void OnRender(DrawingContext dc)
		{
			double w = ActualWidth, h = ActualHeight;
			FilesLook look = _h._look;
			_letter = _letter > 0.0 ? _letter : Line("0", 0, look.Ink).Width;
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
			int top = (int)_h._down.Value, first = Math.Min(_h._at, _h._from), last = Math.Max(_h._at, _h._from);
			bool keys = IsKeyboardFocused;
			for (int row = top; row < _h.Rows; row++)
			{
				double y = (row - top) * LineH;
				if (y >= h)
				{
					break;
				}
				OneLine offset = Line((row * PerLine).ToString("x8"), 1, look.Ink2);
				double down = Math.Round(y + (LineH - offset.Height) / 2.0);
				offset.Draw(dc, 12.0, down);
				for (int i = 0; i <= PerLine - 1; i++)
				{
					int at = row * PerLine + i;
					if (at > _h._length)
					{
						break;
					}
					bool marked = at >= first && at < last, caret = at == _h._at && first == last;
					Rect number = new Rect(Math.Round(X(i) - _letter * 0.5), y + 1.0, Math.Round(Cell), LineH - 2.0), letter = new Rect(Math.Round(Words + i * _letter), y + 1.0, Math.Ceiling(_letter), LineH - 2.0);
					if (marked || caret)
					{
						double r = look.Mac ? 4.0 : look.Round > 0.0 ? 2.0 : 0.0;
						bool strong = keys && !_h._letters, strongWord = keys && _h._letters;
						dc.DrawRoundedRectangle(strong && marked ? look.Drop : look.SidePicked, strong && caret ? look.DropEdge : null, number, marked ? 0.0 : r, marked ? 0.0 : r);
						dc.DrawRectangle(strongWord && marked ? look.Drop : look.SidePicked, strongWord && caret ? look.DropEdge : null, letter);
						if (strong && caret && _h._half)
						{
							dc.DrawRectangle(look.Accent, null, new Rect(number.X + _letter * 1.5, number.Bottom - 3.0, _letter, 2.0));
						}
					}
					if (at == _h._length)
					{
						break;
					}
					byte b = _h._data[at];
					Line(Two(b), b == 0 ? 1 : 0, b == 0 ? look.Ink2 : look.Ink).Draw(dc, X(i), down);
					bool seen = b is >= 32 and < 127 or >= 161;
					Line(seen ? ((char)b).ToString() : "·", seen ? 0 : 1, seen ? look.Ink : look.Ink2).Draw(dc, Words + i * _letter, down);
				}
			}
		}

		private static string Two(byte b) => b.ToString("x2");

		private (int At, bool Letters) Find(Point p)
		{
			int row = (int)_h._down.Value + (int)Math.Floor(Math.Max(0.0, p.Y) / LineH), i;
			bool letters = p.X >= Words - _letter;
			if (letters)
			{
				i = (int)Math.Floor((p.X - Words) / _letter);
			}
			else
			{
				double x = p.X - Left + _letter * 0.5;
				i = (int)Math.Floor((x >= 8.0 * Cell + _letter ? x - _letter : x) / Cell);
			}
			return (Math.Clamp(row * PerLine + Math.Clamp(i, 0, PerLine - 1), 0, _h._length), letters);
		}

		protected override void OnMouseDown(MouseButtonEventArgs e)
		{
			if (e.ChangedButton != MouseButton.Left)
			{
				return;
			}
			e.Handled = true;
			Focus();
			(int at, _h._letters) = Find(e.GetPosition(this));
			_h.Go(at, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
			CaptureMouse();
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			if (IsMouseCaptured && Find(e.GetPosition(this)).At is int at)
			{
				// (from the byte where it began up to the one under the mouse, that one included)
				_h.Go(at >= _h._from && at < _h._length && at != _h._from ? at + 1 : at, true);
			}
		}

		protected override void OnMouseUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

		protected override void OnMouseWheel(MouseWheelEventArgs e)
		{
			e.Handled = true;
			_h._down.Value = Math.Clamp(_h._down.Value - e.Delta / 120.0 * 3.0, 0.0, _h._down.Maximum);
		}

		protected override void OnKeyDown(KeyEventArgs e)
		{
			if ((Keyboard.Modifiers & ModifierKeys.Alt) == 0)
			{
				if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.Control)
				{
					_h._letters = !_h._letters;
					InvalidateVisual();
					e.Handled = true;
					return;
				}
				e.Handled = _h.Key_(e.Key, Keyboard.Modifiers.HasFlag(ModifierKeys.Control), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
			}
		}

		protected override void OnTextInput(TextCompositionEventArgs e)
		{
			if (e.Text.Length > 0 && !char.IsControl(e.Text[0]))
			{
				e.Handled = true;
				_h.Type(e.Text);
			}
		}
	}
}
