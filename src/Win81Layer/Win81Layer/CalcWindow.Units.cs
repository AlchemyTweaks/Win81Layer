#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// The converter: two numbers with their units, and each of them can be typed, a calculation too.
internal sealed partial class CalcWindow
{
	private CalcKindOf _kind = null!;

	private CalcUnit _unitFrom = null!, _unitTo = null!;

	private CalcCard? _from, _to;

	private bool _lower;      // the lower one is typed in

	private string _unitText = "1";

	private StackPanel? _kinds;

	private TextBlock? _ratio;

	private CalcPick? _pick;

	private CalcNumber? _across;   // what came out at the other side

	private CalcNumber? Converted => _across;

	private CalcUnit UnitHere => _lower ? _unitTo : _unitFrom;

	private CalcUnit UnitThere => _lower ? _unitFrom : _unitTo;

	private CalcCard Here => _lower ? _to! : _from!;

	private CalcCard There => _lower ? _from! : _to!;

	// The units that were used last with this kind.
	private void Choose(CalcKindOf kind)
	{
		string[] kept = (Kept("units." + kind.Id) ?? "").Split(' ');
		CalcUnit? Of(int i) => kept.Length == 2 ? kind.Units.FirstOrDefault(u => u.Id == kept[i]) : null;
		(_kind, _unitFrom, _unitTo) = (kind, Of(0) ?? kind.From, Of(1) ?? kind.To);
	}

	private void KeepUnits()
	{
		Keep("units", _kind.Id);
		Keep("units." + _kind.Id, _unitFrom.Id + " " + _unitTo.Id);
	}

	private void UnitParts()
	{
		if (_kind == null)
		{
			string? kept = Kept("units");
			Choose(CalcKindOf.All.FirstOrDefault(k => k.Id == kept) ?? CalcKindOf.All[0]);
		}
		_pick = null;
		_own = true;
		_from = CardOf(false);
		_to = CardOf(true);
		_own = false;
		_box = Here.Box;
		Here.On = true;
		_own = true;
		_box.Text = _unitText;
		_own = false;
		_done = true;
		UIElement kinds = Group(ActMenu(0, _kind.Name, "What to convert (F3)", KindMenu));
		if (kinds is FrameworkElement at)
		{
			(at.HorizontalAlignment, at.Margin) = (HorizontalAlignment.Left, default);
		}
		_ratio = Text("", 12.0, L.Ink2);
		_ratio.HorizontalAlignment = HorizontalAlignment.Center;
		CalcKey swap = Key(CalcPart.Act, "\uE8CB", "Swap the two (F8)", Swap, sign: true, id: "swap");
		_copied = new CalcSaid(_paint, _ratio, "Copied") { Middle = true };
		Forward(kinds, p => p.Kind);
		Forward(_from, p => p.From);
		Forward(_to, p => p.To);
		Forward(swap, p => p.Swap);
		_desk.Put(_ratio, p => p.Ratio);
		_desk.Put(_copied, p => p.Ratio);
		_desk.Put(KindPane(), p => p.Kinds);
	}

	private CalcCard CardOf(bool second)
	{
		CalcUnit unit = second ? _unitTo : _unitFrom;
		TextBox box = Field(second ? "The number in the other unit" : "The number to convert", "");
		(box.FontFamily, box.FontWeight, box.Foreground) = (_paint.Number.FontFamily, _paint.Number.Weight, L.Ink);
		FilesButton b = null!;
		b = new FilesButton(L, 0, unit.Name, second ? "Unit below (F5)" : "Unit above (F4)", () => Pick(second), menu: true);
		CalcCard card = new CalcCard(_paint, box, b) { Sign = unit.Sign };
		card.BoxTaken = () => Turn(second);
		return card;
	}

	// The other field is typed in now: its number loses the signs between the thousands, and the next digit begins anew.
	private void Turn(bool second)
	{
		if (_lower == second || _from == null)
		{
			return;
		}
		CalcNumber? n = _across;
		There.On = true;
		Here.On = false;
		_lower = second;
		_box = Here.Box;
		if (n is { } x)
		{
			_own = true;
			_box.Text = Plain(x.Short(Useful));
			_own = false;
			_box.CaretIndex = _box.Text.Length;
			(_now, _done) = (x, true);
		}
		_unitText = _box.Text;
		Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, (Action)delegate
		{
			if (_mode == CalcMode.Convert && !IsOver)
			{
				(CalcNumber? now, bool done) = (_now, _done);
				Across();
				(_now, _done) = (now, done);
			}
		});
	}

	private const int Useful = 10;   // (as many as are of use)

	private void Across()
	{
		_unitText = _box.Text;
		bool plain = _box.Text.Trim().TrimStart('\u2212').All(c => char.IsAsciiDigit(c) || c is '.' or ',');
		CalcNumber? n = null;
		_across = null;
		_reader.Last = _last;
		try
		{
			n = _reader.Read(_box.Text, unfinished: true);
			_across = n is { } x ? CalcUnit.From(x, UnitHere, UnitThere) : null;
		}
		catch (CalcTrouble)
		{
		}
		_now = n;
		_own = true;
		There.Box.Text = _across is { } y ? y.Short(Useful).Text(Culture, groups: true) : "";
		_own = false;
		if (n is { } v && !plain)
		{
			SayRatio($"{_box.Text.Trim()} = {v.Short(Useful).Text(Culture, groups: true)} {UnitHere.Sign}");
		}
		else
		{
			SayRatio($"1 {_unitFrom.Sign} = {CalcUnit.From(CalcNumber.Of(1), _unitFrom, _unitTo).Short(Useful).Text(Culture, groups: true)} {_unitTo.Sign}");
		}
		ListSoon();
	}

	private void SayRatio(string words, bool trouble = false)
	{
		if (_ratio != null)
		{
			_ratio.Text = words;
			_ratio.Foreground = trouble ? L.Pal.Error : L.Ink2;
		}
	}

	private bool EqualUnit(string text)
	{
		_reader.Last = _last;
		if (_reader.Read(text) is not { } n)
		{
			return false;
		}
		_last = n;
		_own = true;
		_box.Text = Plain(n);
		_own = false;
		_box.CaretIndex = _box.Text.Length;
		Across();
		(_now, _done) = (n, true);
		return true;
	}

	private void Swap()
	{
		(_unitFrom, _unitTo) = (_unitTo, _unitFrom);
		// (the number that was typed stays where it was typed)
		(CalcNumber? now, bool done) = (_now, _done);
		NewUnits();
		(_now, _done) = (now, done);
	}

	private void NewUnits()
	{
		KeepUnits();
		foreach ((CalcCard card, CalcUnit unit) in new[] { (_from!, _unitFrom), (_to!, _unitTo) })
		{
			card.Unit.Shows(0, unit.Name);
			card.Sign = unit.Sign;
			card.InvalidateMeasure();
		}
		Across();
	}

	// ----- kinds

	private void SetKind(CalcKindOf kind)
	{
		if (kind == _kind)
		{
			BackToWork();
			return;
		}
		Choose(kind);
		KeepUnits();
		EndPick();
		_lower = false;
		_unitText = "1";
		Parts();
		_desk.Again();
		Come(1);
		BackToWork();
	}

	private ContextMenu KindMenu() => Menu(CalcKindOf.All.Select(k => (object)TaskbarContextMenu.Choice(k.Name, k == _kind, () => SetKind(k))).ToArray());

	// On a wide window the kinds stand at the left, all at once.
	private FrameworkElement KindPane()
	{
		_kinds = new StackPanel();
		foreach (CalcKindOf k in CalcKindOf.All)
		{
			_kinds.Children.Add(new CalcRow(_paint, k.Name, "", false, () => SetKind(k)) { On = k == _kind, Large = true });
		}
		ScrollViewer scroll = new ScrollViewer { Content = _kinds, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, OverridesDefaultStyle = true, Template = NotesEditor.View, Margin = new Thickness(6.0) };
		return Mac ? Pane(scroll, default) : new Border { Child = scroll, BorderBrush = L.Line, BorderThickness = new Thickness(0.0, 0.0, 1.0, 0.0), Background = Kind == StyleKind.Windows7 ? L.Bar : Brushes.Transparent };
	}

	// ----- the list of units

	private void Pick(bool second)
	{
		if (_pick != null)
		{
			EndPick();
			return;
		}
		TextBlock none = Text("No unit like that.", 12.0, L.Ink2);
		(none.HorizontalAlignment, none.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
		_pick = new CalcPick(_paint, base.Field("Search all units", double.NaN), second ? _unitTo : _unitFrom, none, asked => Found(asked, second), delegate(CalcUnit u)
		{
			EndPick();
			Taken(u, second);
			BackToWork();
		}, delegate
		{
			EndPick();
			BackToWork();
		});
		_desk.Put(_pick, p => p.Pick, above: 5);
		_desk.Again();
		_pick.Box.Focus();
	}

	// Those of this kind; with a word, those of all kinds too, the best of this kind first.
	private IEnumerable<CalcUnit> Found(string asked, bool second)
	{
		if (asked.Length == 0)
		{
			return _kind.Units;
		}
		CalcUnit[] here = _kind.Units.Where(u => u.Matches(asked)).OrderBy(u => u.Rank(asked)).ToArray();
		return here.Concat(CalcKindOf.Every.Where(u => u.Kind != _kind && u.Matches(asked)).OrderBy(u => u.Rank(asked)));
	}

	private void Taken(CalcUnit u, bool second)
	{
		if (u.Kind != _kind)
		{
			Choose(u.Kind);
			if (second)
			{
				(_unitFrom, _unitTo) = (_unitFrom == u ? _unitTo : _unitFrom, u);
			}
			else
			{
				(_unitFrom, _unitTo) = (u, _unitTo == u ? _unitFrom : _unitTo);
			}
			KeepUnits();
			Parts();
			_desk.Again();
			return;
		}
		// (the same unit twice: the two change places)
		if (second)
		{
			(_unitFrom, _unitTo) = (_unitFrom == u ? _unitTo : _unitFrom, u);
		}
		else
		{
			(_unitFrom, _unitTo) = (u, _unitTo == u ? _unitFrom : _unitTo);
		}
		(CalcNumber? now, bool done) = (_now, _done);
		NewUnits();
		(_now, _done) = (now, done);
	}

	private void EndPick()
	{
		if (_pick != null)
		{
			_desk.Take(_pick);
			_pick = null;
			_desk.Again();
		}
	}

	// ----- the number in all units, in the pane at the right

	private bool _listing;

	// (after what is typed has been drawn, and once for several keys that come quickly)
	private void ListSoon()
	{
		if (_listing || _history == null)
		{
			return;
		}
		_listing = true;
		Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, (Action)delegate
		{
			_listing = false;
			if (!IsOver)
			{
				ListUnits();
			}
		});
	}

	private void ListUnits()
	{
		if (_history == null || _mode != CalcMode.Convert)
		{
			return;
		}
		if (_list.Children.Count != _kind.Units.Length || (_list.Children[0] as CalcRow)?.Tag != _kind.Units[0])
		{
			_list.Children.Clear();
			foreach (CalcUnit u in _kind.Units)
			{
				_list.Children.Add(new CalcRow(_paint, u.Name, "", true, delegate
				{
					Taken(u, !_lower);
					BackToWork();
				}) { Tag = u });
			}
			_nothing.Visibility = Visibility.Collapsed;
		}
		foreach (CalcRow r in _list.Children)
		{
			CalcUnit u = (CalcUnit)r.Tag;
			string s = "";
			try
			{
				s = _now is { } n ? CalcUnit.From(n, UnitHere, u).Short(Useful).Text(Culture, groups: true) + " " + u.Sign : u.Sign;
			}
			catch (CalcTrouble)
			{
				s = "\u2013 " + u.Sign;
			}
			r.Right = s;
			if (r.On != (u == UnitHere || u == UnitThere))
			{
				r.On = u == UnitHere || u == UnitThere;
			}
		}
	}

	private bool PressedUnit(Key key, bool ctrl, bool shift, bool alt)
	{
		switch (key)
		{
		case System.Windows.Input.Key.Tab when !ctrl && !alt:
			There.Box.Focus();
			if (!IsActive)
			{
				Turn(!_lower);   // (a window that is not in front gives nobody the keyboard)
			}
			return true;
		case System.Windows.Input.Key.F3: Below(KindMenu(), _from!); return true;
		case System.Windows.Input.Key.F4 when !alt: Pick(false); return true;
		case System.Windows.Input.Key.F5: Pick(true); return true;
		case System.Windows.Input.Key.F8: Flash("swap"); Swap(); return true;
		case System.Windows.Input.Key.Up when !ctrl: if (_lower) { PressedUnit(System.Windows.Input.Key.Tab, false, false, false); } return true;
		case System.Windows.Input.Key.Down when !ctrl: if (!_lower) { PressedUnit(System.Windows.Input.Key.Tab, false, false, false); } return true;
		}
		return false;
	}

	// ----- for the tests

	internal (string From, string To, string Ratio) QaCards => (_from!.Box.Text, _to!.Box.Text, _ratio!.Text);

	internal (string Kind, string From, string To) QaUnits => (_kind.Id, _unitFrom.Id, _unitTo.Id);

	internal void QaKind(string id) => SetKind(CalcKindOf.All.First(k => k.Id == id));

	internal void QaUnit(string id, bool second) => Taken(CalcKindOf.Every.First(u => u.Id == id && (u.Kind == _kind || CalcKindOf.Every.Count(x => x.Id == id) == 1)), second);

	internal void QaPick(bool second) => Pick(second);

	internal CalcPick? QaPicks => _pick;

	internal string[] QaAll => _list.Children.Cast<CalcRow>().Select(r => r.Right).ToArray();
}
