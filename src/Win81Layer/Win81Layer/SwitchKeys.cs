#nullable enable

using System;
using System.Collections.Generic;

namespace Win81Layer;

internal enum SwitchStep
{
	Open,
	OpenBack,
	Next,
	Back,
	NextWindow,
	BackWindow,
	Go,
	Leave
}

// Alt+Tab, on the keyboard hook that is there anyway. While it is open every key is its own, so nothing typed with Alt held
// reaches the program in front; the hook asks nothing of any window here.
internal sealed class SwitchKeys
{
	private const int Tab = 9, Escape = 27, Left = 37, Up = 38, Right = 39, Down = 40, Grave = 192;

	private readonly HashSet<int> _held = new HashSet<int>();

	private bool _open, _owed;

	internal bool Open => _open;

	// True: the key goes no further. plain: neither Ctrl nor the Windows key is held.
	internal bool Key(int vk, bool down, bool alt, bool shift, bool plain, Func<bool> may, Action<SwitchStep, int> step)
	{
		bool itsAlt = vk is 18 or 164 or 165;
		if (!down)
		{
			if (itsAlt && (_open || _owed))
			{
				// the program in front has seen Alt go down and nothing after it, which would open its menu: Alt is let go of
				// in its stead, together with another key
				SwitchStep last = _open ? SwitchStep.Go : SwitchStep.Leave;
				_open = _owed = false;
				step(last, vk);
				return true;
			}
			return _held.Remove(vk);
		}
		if (vk == Tab && alt && plain && (_open || may()))
		{
			_held.Add(vk);
			SwitchStep to = _open ? (shift ? SwitchStep.Back : SwitchStep.Next) : shift ? SwitchStep.OpenBack : SwitchStep.Open;
			_open = true;
			step(to, 0);
			return true;
		}
		if (!_open || itsAlt || vk is 16 or 17 or (>= 160 and <= 163))
		{
			_held.Remove(vk);
			return false;
		}
		_held.Add(vk);
		switch (vk)
		{
		case Escape:
			_open = false;
			_owed = true;
			step(SwitchStep.Leave, 0);
			break;
		case Left:
			step(SwitchStep.Back, 0);
			break;
		case Right:
			step(SwitchStep.Next, 0);
			break;
		case Up:
			step(SwitchStep.BackWindow, 0);
			break;
		case Down:
			step(SwitchStep.NextWindow, 0);
			break;
		case Grave:
			step(shift ? SwitchStep.BackWindow : SwitchStep.NextWindow, 0);
			break;
		}
		return true;
	}

	// The hook has missed that Alt was let go of (Windows drops one that is late).
	internal void Lost()
	{
		_open = _owed = false;
		_held.Clear();
	}
}
