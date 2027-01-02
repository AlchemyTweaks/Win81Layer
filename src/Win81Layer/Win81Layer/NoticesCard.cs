#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// Where cards live: the column of banners, and the list. A card knows nothing else of its surroundings.
internal interface INoticesHome
{
	void Click(NoticesCard c);                                  // the card itself, by mouse or keyboard
	void Done(NoticesCard c);                                   // it was opened or answered: it goes
	void Clear(NoticesCard c);                                  // out of the list, with everything under it
	void PutAway(NoticesCard c);                                // off the screen, still in the list
	void Grown(NoticesCard c);                                  // it needs another height now
	void Write(NoticesCard c);                                  // somebody wants to write in it
	void LeftField(NoticesCard c);                                   // ... and has left its field
	void Grab(NoticesCard c, bool on);                          // the hand is on it: it stands still where it is; off: it goes on
	void Hold(NoticesCard c, bool on);                          // a menu is open or a program works on an answer
	void ShowList();
	void Move();                                                // something of a card moves: Step has to be called
	bool Points { get; }                                        // false: the pointer only lies where the card has come to
	bool Press(NoticesCard c);                                  // false: nobody meant this press
	bool Drag(NoticesCard c, double by, double speed, bool end); // false: cards do not follow the hand here
}

// One notification, drawn: closed and opened, as a banner and in the list, in all four styles. The sizes come from NoticesLook.
// Its place belongs to its home; its height, its light and the change of its words are its own.
internal sealed class NoticesCard : Canvas
{
	internal readonly NoticesLook L;

	internal readonly INoticesHome Home;

	internal readonly bool InList;

	internal readonly double Wide;

	internal Notice N { get; private set; }

	// How many older ones lie under it, and how many it stands for in all (a pile, a chat, the same text again).
	internal int Under { get; private set; }

	internal int Stands { get; private set; } = 1;

	private readonly NoticesDraws _body = new NoticesDraws(hit: true), _lit = new NoticesDraws(), _ring = new NoticesDraws();

	private readonly Canvas _inside = new Canvas();

	private NoticesDraws _head = new NoticesDraws(), _text = new NoticesDraws(), _rest = new NoticesDraws();

	private readonly List<NoticesDraws> _ghosts = new List<NoticesDraws>();

	private readonly List<NoticesKey> _keys = new List<NoticesKey>();       // of the program, in its order

	private readonly List<NoticesField> _fields = new List<NoticesField>();

	private readonly List<(NoticeInput Input, NoticesKey Key)> _picks = new List<(NoticeInput, NoticesKey)>();

	private readonly Dictionary<string, string> _picked = new Dictionary<string, string>();

	private NoticesKey? _code, _quick, _expand, _dots, _fail, _more;

	private readonly NoticesKey _close;

	private Brush? _tile;

	internal readonly TranslateTransform Place = new TranslateTransform();

	private readonly ScaleTransform _size = new ScaleTransform(1.0, 1.0);

	internal bool Open { get; private set; }

	private bool Bare => InList && !L.Mac;   // on a panel, under the name of its program

	internal NoticesCard(NoticesLook l, INoticesHome home, Notice n, double wide, bool inList)
	{
		(L, Home, N, Wide, InList) = (l, home, n, wide, inList);
		(Width, Focusable, FocusVisualStyle, UseLayoutRounding) = (wide, true, null, false);
		RenderTransform = new TransformGroup { Children = { _size, Place } };
		_close = new NoticesKey(l, NoticesForm.Close, "", NoticesSign.Close, "Clear", () => Home.Clear(this), "Del");
		_body.What.Add(Back);
		_lit.What.Add(Light);
		_lit.Opacity = 0.0;
		_ring.What.Add(Ring);
		_ring.Visibility = Visibility.Hidden;
		Children.Add(_body);
		Children.Add(_lit);
		Children.Add(_inside);
		Children.Add(_ring);
		Children.Add(_close);
		_inside.Children.Add(_text);
		_inside.Children.Add(_rest);
		_inside.Children.Add(_head);
		Parts();
		Open = l.Folds && !n.Hide && Typed;   // (an answer that was begun is there to go on with)
		Lay();
		_tall.Jump(_high);
		Fit();
	}

	// --- what it shows ------------------------------------------------------------------------------------------------------------

	internal void Say(Notice n, int under, int stands)
	{
		bool words = n.Title != N.Title || !n.Lines.SequenceEqual(N.Lines) || n.Progress != N.Progress || n.Code != N.Code;
		bool parts = !ReferenceEquals(n.Buttons, N.Buttons) && !n.Buttons.SequenceEqual(N.Buttons) || !ReferenceEquals(n.Inputs, N.Inputs) && !n.Inputs.SequenceEqual(N.Inputs) || n.Code != N.Code || n.Answers != N.Answers || n.Kind != N.Kind;
		bool other = NoticesDrafts.Key(n) != NoticesDrafts.Key(N), back = _taken && n.Id != N.Id;
		(N, Under, Stands) = (n, under, stands);
		if (other || back)
		{
			(_failed, _again, _taken) = ("", null, false);
		}
		if (other)
		{
			_picked.Clear();
		}
		if (parts || other && Offers)
		{
			Parts(other);
		}
		Redo(words ? Swap.Words : Swap.None);
		_tile = null;
		_body.InvalidateVisual();
		(UIElementAutomationPeer.FromElement(this) as Peer)?.InvalidatePeer();
	}

	// What can be pressed and written in. A field in which something stands already is kept: nobody types twice. other: of another notice
	// (the next one of a pile): what was written is the answer to the one before.
	private void Parts(bool other = false)
	{
		NoticesField[] before = _fields.ToArray();
		foreach (UIElement e in _keys.Cast<UIElement>().Concat(_picks.Select(static p => p.Key)).Concat(new[] { _code, _quick, _expand, _dots, _fail, _more }.OfType<UIElement>()))
		{
			_inside.Children.Remove(e);
		}
		_keys.Clear();
		_fields.Clear();
		_picks.Clear();
		(_code, _quick, _expand, _dots, _fail, _more) = (null, null, null, null, null, null);
		NoticesKey Key(NoticesForm form, string word, NoticesSign sign, string name, Action act, string? key = null)
		{
			NoticesKey k = new NoticesKey(L, form, word, sign, name, act, key);
			_inside.Children.Add(k);
			return k;
		}
		if (N.Code.Length > 0)
		{
			_code = Key(NoticesForm.Small, "", NoticesSign.None, "Copy the code", CopyCode, "Ctrl+C");
		}
		if (N.Kind == NoticeKind.Summary && N.Buttons.Count == 0)
		{
			Key_("Show", 0).Main = true;
			Key_("Later", 1);
		}
		else if (N.Answers || N.Kind == NoticeKind.Shell)
		{
			for (int i = 0; i < N.Buttons.Count; i++)
			{
				NoticeButton b = N.Buttons[i];
				NoticeInput? beside = b.Beside.Length > 0 ? N.Inputs.FirstOrDefault(x => x.Id == b.Beside && !x.Chooses) : null;
				if (b.InMenu || beside != null)
				{
					continue;   // (in the menu, or the sign in the field itself)
				}
				NoticesKey k = Key_(NoticesWords.Clean(b.Words) is { Length: > 0 } w ? w : "Button " + (i + 1), i);
				(k.Main, k.Danger) = (b.Tone == NoticeTone.Good || N.Kind == NoticeKind.Shell && i == 0, b.Tone == NoticeTone.Danger);
				if (b.Tip.Length > 0)
				{
					k.ToolTip = NoticesWords.Clean(b.Tip);
				}
			}
			foreach (NoticeInput input in N.Inputs)
			{
				if (input.Chooses)
				{
					_picked.TryAdd(input.Id, NoticesDrafts.Of(N, input.Id) is string had && input.Choices!.Any(c => c.Id == had) ? had : Plain(input));
					NoticesKey k = Key(NoticesForm.Key, "", NoticesSign.Down, "", delegate { }, null);
					k.Click += delegate { Choose(input, k); };
					k.LeftWords = true;
					_picks.Add((input, k));
					Picked(input, k);
					continue;
				}
				int send = Enumerable.Range(0, N.Buttons.Count).FirstOrDefault(i => N.Buttons[i].Beside == input.Id, -1);
				NoticesField? old = other ? null : before.FirstOrDefault(f => f.Input.Id == input.Id && (f.Words.Length > 0 || f.Box.IsKeyboardFocused) && f.Send != null == send >= 0);
				NoticesField field = old ?? new NoticesField(L, input, send >= 0 ? NoticesWords.Clean(N.Buttons[send].Words) is { Length: > 0 } s ? s : "Send" : "Send", NoticesDrafts.Of(N, input.Id), send >= 0);
				field.Act = send >= 0 ? () => Do(send) : null;
				field.Grew = () => Redo(Swap.None);
				field.Wanted = () => Home.Write(this);
				field.Left = () => { Focus(); Home.LeftField(this); Home.Hold(this, false); };
				field.Written = () => NoticesDrafts.Keep(N, input.Id, field.Words, input.Value);
				if (old == null)
				{
					_inside.Children.Add(field);
				}
				_fields.Add(field);
			}
		}
		else if (NoticesWords.Answer(N) is { Length: > 0 } answer)
		{
			Key_(answer, -1);
		}
		foreach (NoticesField f in before.Except(_fields))
		{
			_inside.Children.Remove(f);
		}
		_quick = Key(NoticesForm.Small, "Options", NoticesSign.Down, "Options", () => Unfold(true), "Space");
		_expand = Key(NoticesForm.Sign, "", NoticesSign.Down, "Show more", () => Unfold(!Open), "Space");
		_dots = Key(NoticesForm.Sign, "", NoticesSign.More, "More", () => Menu(_dots), "Shift+F10");
		_more = Key(NoticesForm.Key, "More", NoticesSign.Down, "More buttons", MoreButtons);
		_fail = Key(NoticesForm.Link, "", NoticesSign.None, "", () => (_again ?? (() => Do(-1)))());

		NoticesKey Key_(string word, int number)
		{
			NoticesKey k = Key(NoticesForm.Key, word, NoticesSign.None, word, () => Do(number));
			k.Number = number;
			_keys.Add(k);
			return k;
		}
	}

	private static string Plain(NoticeInput input) => input.Value.Length > 0 || input.Choices!.Count == 0 ? input.Value : input.Choices[0].Id;

	private string _failed = "";

	private Action? _again;   // what a click on the red line does; null: it opens the program

	// The program takes it back while somebody writes in it: the words stay, and it says so. What is sent now will not arrive, and then it says that.
	private bool _taken;

	internal void TakenBack()
	{
		_taken = true;
		string program = Short(NoticesWords.Clean(N.Name));
		(_failed, _again) = ("Taken back by " + program, null);
		Redo(Swap.None);
		NoticesSay.Out(this, _failed, N.Id);
	}

	internal bool Typed => _fields.Any(static f => f.Words.Trim().Length > 0 && f.Words != f.Input.Value);

	internal bool Writes => _fields.Any(static f => f.Box.IsKeyboardFocused);

	// Something to do besides opening it.
	private bool Offers => _keys.Count > 0 || _fields.Count > 0 || _picks.Count > 0;

	// A call, an alarm, a reminder, and what we say ourselves: their buttons are there from the start, also on a Mac.
	private bool Waits => N.Scenario is not NoticeScenario.Normal || N.Kind is NoticeKind.Summary or NoticeKind.Shell;

	private bool Folded => L.Folds && !Open && !Waits;

	// --- measures -----------------------------------------------------------------------------------------------------------------

	private double _high;      // as it is laid out

	private bool _longer;      // there is more of the text than the closed card shows

	private double _fadeFrom = -1.0;   // from here on the lines make room for the button that came with the pointer

	internal double High => _high;

	internal double Front => _high - Under * NoticesLook.Edge;

	private readonly List<(FrameworkElement What, Rect At)> _places = new List<(FrameworkElement, Rect)>();

	private enum Swap { None, More, Words }

	private static double Mid(OneLine l, double y, double line) => Math.Round(y + (line - l.Height) / 2.0);

	private void Lay()
	{
		_places.Clear();
		_text.Width = _head.Width = _rest.Width = _body.Width = _lit.Width = _ring.Width = Wide;
		NoticesLook l = L;
		List<Action<DrawingContext>> head = _head.What, text = _text.What, rest = _rest.What;
		head.Clear();
		text.Clear();
		rest.Clear();
		bool hidden = N.Hide && !_over && !Open, all = Open, mac = l.Mac, bare = Bare;
		string title = hidden ? NoticesWords.Clean(N.Name) : NoticesWords.Title(N);
		string[] lines = NoticesWords.Lines(N);
		if (N.Progress?.Title is { Length: > 0 } of)
		{
			lines = lines.Append(NoticesWords.Clean(of)).ToArray();
		}
		NoticePicture? face = N.Hide ? null : N.Face, picture = N.Hide ? null : N.Picture;
		string name = NoticesWords.Clean(N.Name);
		// (on a tile of 8.1 the picture fills the left end, and the sign of the program lies in the lower right corner)
		double left = bare || mac ? 12.0 : l.Eleven ? 14.0 : l.Metro ? 16.0 : 12.0, right = Wide - (bare ? 12.0 : mac || l.Eleven ? 14.0 : l.Metro ? 16.0 : 13.0);
		double top = bare ? 9.0 : mac ? 10.0 : l.Eleven ? 8.0 : l.Metro ? 17.0 : 11.0, x = left, y = top;
		// a wide picture stands over everything in Windows 11, as it does there
		if (l.Eleven && !bare && picture is { Hero: true })
		{
			double h = Math.Min(180.0, Math.Round(Wide * picture.Image.Height / Math.Max(1.0, picture.Image.Width)));
			Rect hero = new Rect(0.0, 0.0, Wide, h);
			ImageSource over = picture.Image;
			rest.Add(dc => Image(dc, over, hero, new Rect(0.0, 0.0, Wide, h + 40.0), l.Round, hero));
			rest.Add(dc => dc.DrawRectangle(l.Line, null, new Rect(0.0, h - 1.0, Wide, 1.0)));
			y += h;
			picture = null;
		}
		string when = InList ? NoticesTime.When(N.Shown ?? N.When, DateTimeOffset.Now) : (DateTimeOffset.Now - N.When).TotalSeconds < 90.0 ? "now" : NoticesTime.When(N.When, DateTimeOffset.Now);
		double small = l.Eleven && !bare ? 12.0 : l.SmallSize;
		bool noIcon = N.Icon == null && face == null;
		double end = right, shift = 0.0, countX = -1.0, countY = 0.0;
		bool photo = false;   // (the left end of a tile)
		if (l.Eleven && !bare)
		{
			// --- the head of Windows 11: sign, name, time, and the small signs at the right
			double middle = y + 12.0;
			Rect icon = new Rect(left, middle - 8.0, 16.0, 16.0);
			head.Add(dc => Icon(dc, icon));
			double at = Wide - 6.0;
			void Small(NoticesKey k)
			{
				at -= 24.0;
				_places.Add((k, new Rect(at, middle - 12.0, 24.0, 24.0)));
			}
			Small(_close);
			Small(_dots!);
			_headSigns = at;
			OneLine time = new OneLine(when, l.Face, small, l.Ink2, 1.0);
			double count = Counter(head, Stands, 0.0, 0.0, measure: true), room = at - 24.0 - left - 24.0 - 12.0 - time.Width - (count > 0.0 ? count + 8.0 : 0.0);
			OneLine who = new OneLine(name, l.Face, small, l.Ink2, 1.0, Math.Max(40.0, room));
			double tx = left + 24.0 + who.Width + 8.0;
			head.Add(dc => who.Draw(dc, left + 24.0, Mid(who, middle - 8.0, 16.0)));
			head.Add(dc => time.Draw(dc, tx, Mid(time, middle - 8.0, 16.0)));
			if (count > 0.0)
			{
				Counter(head, Stands, tx + time.Width + 8.0, middle - 8.0);
			}
			y += 26.0;
			if (face != null && !hidden)
			{
				Rect f = new Rect(left, y + 2.0, 40.0, 40.0);
				head.Add(dc => Face(dc, face, f));
				x = left + 40.0 + 12.0;
			}
			_dots!.Visibility = Visibility.Visible;
		}
		else
		{
			// --- the others: sign at the left, time and count at the right of the title
			if (mac || l.Aero && !bare)
			{
				x = mac ? 54.0 : 56.0;
			}
			else if (!bare && l.Metro)
			{
				ImageSource? fills = hidden ? null : face?.Image ?? (picture is { Hero: false } ? picture.Image : null);
				if (fills != null)
				{
					Rect f = l.High ? new Rect(2.0, 2.0, 88.0, 86.0) : new Rect(0.0, 0.0, 90.0, 90.0);
					head.Add(dc => Image(dc, fills, f, f, 0.0, f));
					(x, photo) = (104.0, true);
				}
			}
			else if (bare && face != null && !hidden)
			{
				Rect f = new Rect(left, y + 2.0, 32.0, 32.0);
				head.Add(dc => Face(dc, face, f, badge: false));
				x = left + 42.0;
			}
			double off = Math.Round(l.TitleSize * 1.079) - Math.Round(small * 1.079);   // (both stand on one line)
			OneLine time = new OneLine(when, l.Face, small, l.Ink2, 1.0);
			double signs = l.Aero && !bare ? 20.0 : 0.0;   // (the x of Windows 7 is always there)
			end = right - signs;
			double ty = y + off + (l.TitleLine - l.TitleSize * 1.33) / 2.0;
			double tx = Math.Round(end - time.Width);
			NoticesDraws under = _time;
			under.What.Clear();
			under.What.Add(dc => time.Draw(dc, tx, Math.Round(ty)));
			end = tx - 8.0;
			double count = Counter(head, Stands, 0.0, 0.0, measure: true);
			if (count > 0.0)
			{
				(countX, countY) = (end + 2.0 - count, y + (l.TitleLine - 16.0) / 2.0 - (mac ? 1.0 : 0.0));   // (on a Mac "Options" comes under it)
				end = countX - 8.0;
			}
			if (!bare && noIcon && !hidden && title != name && N.Kind != NoticeKind.Summary)
			{
				// the title comes first: a name for which there is no room is left out (half a name says nothing), its sign stands on the card
				OneLine who = new OneLine(name, l.Face, small, l.Ink2, 1.0);
				double free = end - x - new OneLine(title, l.Strong, l.TitleSize, l.TitleInk, 1.0).Width - 10.0;
				if (who.Width > free)
				{
					who = new OneLine("", l.Face, small, l.Ink2, 1.0);
				}
				QaWho = who.Width > 0.0 ? name : "";
				double wx = Math.Round(end - who.Width);
				head.Add(dc =>
				{
					if (!l.Metro || !Turned)
					{
						who.Draw(dc, wx, Math.Round(ty) + shift);   // (not with the time: only that makes room for the signs, and on a tile both)
					}
				});
				end = who.Width > 0.0 ? wx - 10.0 : end - 2.0;
			}
			else
			{
				end -= 2.0;
			}
			if (_expand != null && bare)
			{
				_expand.Visibility = Visibility.Collapsed;
			}
		}
		// --- title and text
		double wide = (l.Metro && !bare ? Wide - 58.0 : right) - x;
		int titles = all ? 4 : 1, most = all ? 8 : 2;
		double titleRoom = l.Eleven && !bare ? right - x : end - x;
		OneLine[] t = OneLine.Wrap(title, l.Strong, l.TitleSize, l.TitleInk, 1.0, titleRoom, hidden ? 1 : titles);
		List<OneLine> rows = new List<OneLine>();
		bool cut = t[^1].Cut;
		for (int i = 0; i < lines.Length; i++)
		{
			if (rows.Count == most)
			{
				cut = true;
				break;
			}
			OneLine[] some = OneLine.Wrap(lines[i], l.Face, l.TextSize, l.Eleven ? l.Ink2 : l.Ink, 1.0, wide, most - rows.Count);
			rows.AddRange(some);
			cut |= some[^1].Cut;
		}
		bool more = cut || !all && (N.From.Length > 0 || picture != null);
		_longer = all || more;
		// (hidden words are not even told by the size of their card: one line, whatever there is)
		int count_ = hidden ? 1 : rows.Count;
		double block = t.Length * l.TitleLine + count_ * l.TextLine;
		double y0 = y;
		// (a title alone stands in the middle; on a tile each one begins at the same height)
		double least = mac ? 52.0 : bare ? 0.0 : l.Metro ? 90.0 : l.Aero ? 56.0 : 0.0;
		bool lone = count_ == 0 && !l.Eleven && !Below(all);
		if (l.Metro && !bare || lone && !bare)
		{
			double closed = Math.Max(least, mac ? 52.0 : 0.0);
			y = y0 = l.Metro ? 18.0 : Math.Round((closed - Math.Min(block, closed - 16.0)) / 2.0);
			if (lone)
			{
				_time.Margin = new Thickness(0.0, y - top, 0.0, 0.0);
			}
		}
		if (!lone)
		{
			_time.Margin = new Thickness(0.0, l.Metro && !bare ? y - top : 0.0, 0.0, 0.0);
		}
		shift = _time.Margin.Top;
		double titleTop = QaTitle = y;
		if (hidden)
		{
			OneLine only = new OneLine(NoticesWords.Hidden, l.Face, l.TextSize, l.Eleven ? l.Ink2 : l.Ink, 1.0, wide);
			double hy = y + l.TitleLine;
			head.Add(dc => { t[0].Draw(dc, x, Mid(t[0], titleTop, l.TitleLine)); only.Draw(dc, x, Mid(only, hy, l.TextLine)); });
		}
		else
		{
			head.Add(dc =>
			{
				for (int i = 0; i < t.Length; i++)
				{
					t[i].Draw(dc, x, Mid(t[i], titleTop + i * l.TitleLine, l.TitleLine));
				}
			});
			double ry = y + t.Length * l.TitleLine;
			text.Add(dc =>
			{
				for (int i = 0; i < rows.Count; i++)
				{
					rows[i].Draw(dc, x, Mid(rows[i], ry + i * l.TextLine, l.TextLine));
				}
			});
		}
		y += block;
		if (!l.Eleven && !bare && (mac || l.Aero))
		{
			// the sign beside the text stands in the middle of the closed card, and stays there when it opens
			double closed = Math.Max(least, top + l.TitleLine + Math.Min(2, count_) * l.TextLine + top);
			Rect icon = new Rect(mac ? 11.0 : 13.0, Math.Round((closed - 32.0) / 2.0), 32.0, 32.0);
			if (face != null && !hidden)
			{
				head.Add(dc => Face(dc, face, icon));
			}
			else
			{
				head.Add(dc => Icon(dc, icon));
			}
		}
		else if (l.Metro && !bare)
		{
			Rect icon = new Rect(Wide - 46.0, 46.0, 30.0, 30.0);
			head.Add(dc => Icon(dc, icon));
		}
		// --- what stands under the text
		bool space = false, flush = false;   // something follows that brings its own free space; a picture reaches the edges of its tile
		void Gap(double g) => y += space ? 8.0 : g;
		if (all && N.From.Length > 0 && !N.Hide)
		{
			OneLine from = new OneLine(NoticesWords.Clean(N.From), l.Face, l.SmallSize, l.Ink2, 1.0, wide);
			double fy = y + 1.0;
			rest.Add(dc => from.Draw(dc, x, Mid(from, fy, 15.0)));
			y += 17.0;
		}
		if (picture != null && (all || !l.Folds && !bare && !l.Metro && !l.Aero))
		{
			double inset = mac ? 8.0 : bare ? left : l.Aero ? 12.0 : l.Metro ? 0.0 : 14.0, pw = Wide - 2.0 * inset;
			double ph = Math.Min(mac ? 164.0 : 180.0, Math.Round(pw * picture.Image.Height / Math.Max(1.0, picture.Image.Width)));
			y = Math.Max(y, l.Metro && !bare ? 90.0 : 0.0);
			y += mac ? 9.0 : l.Metro && !bare ? 0.0 : 10.0;
			Rect p = new Rect(inset, y, pw, ph);
			ImageSource below = picture.Image;
			rest.Add(dc => Image(dc, below, p, p, mac ? 12.0 : l.Inner, p));
			y += ph;
			space = true;
			flush = l.Metro && !bare && _code == null && N.Progress == null;
		}
		if (N.Progress is { } progress && !N.Hide)
		{
			y += l.Metro && !bare ? 0.0 : 7.0;
			double bar = l.Aero ? 8.0 : l.Metro ? 6.0 : 4.0, r = l.Aero ? 2.0 : l.Metro ? 0.0 : 2.0;
			if (l.Metro && !bare)
			{
				y = Math.Max(y + 5.0, 74.0);
			}
			Rect track = new Rect(x, y, wide, bar);
			rest.Add(dc => dc.DrawRoundedRectangle(l.Track, null, track, r, r));
			rest.Add(dc => dc.DrawRoundedRectangle(l.Fill, null, progress.Value is double v ? new Rect(track.X, track.Y, Math.Max(bar, Math.Round(track.Width * Math.Clamp(v, 0.0, 1.0))), bar) : new Rect(track.X + Math.Round(track.Width * 0.3), track.Y, Math.Round(track.Width * 0.4), bar), r, r));
			y += bar;
			string said = NoticesWords.Clean(progress.Status), value = NoticesWords.Clean(progress.ValueWords.Length > 0 ? progress.ValueWords : progress.Value is double share ? Math.Round(share * 100.0) + " %" : "");
			if (said.Length + value.Length > 0)
			{
				OneLine v = new OneLine(value, l.Face, l.SmallSize, l.Ink2, 1.0, wide * 0.55), s = new OneLine(said, l.Face, l.SmallSize, l.Ink2, 1.0, Math.Max(20.0, wide - v.Width - 12.0));
				double wy = y + 3.0;
				rest.Add(dc => { s.Draw(dc, x, Mid(s, wy, 15.0)); v.Draw(dc, x + wide - v.Width, Mid(v, wy, 15.0)); });
				y += 18.0;
			}
		}
		double foot = bare ? 10.0 : mac ? 10.0 : l.Eleven ? 14.0 : l.Metro ? 16.0 : 12.0;
		if (_code != null)
		{
			_code.Word = N.Hide && hidden ? "Copy the code" : _copied ? "Copied" : "Copy " + N.Code;
			y += mac ? 6.0 : 8.0;
			if (l.Metro && !bare)
			{
				y = Math.Max(y, 74.0);
			}
			_places.Add((_code, new Rect(x, y, Math.Min(_code.Want, wide), _code.High)));
			y += _code.High;
			space = true;
			foot = mac ? 12.0 : foot;
		}
		double keysLeft = mac ? x : bare ? left : l.Aero ? x : left, keysRight = mac ? Wide - 8.0 : bare ? right : l.Aero ? Wide - 13.0 : right;
		bool tiled = l.Tiled;
		if (!Folded && Offers || _failed.Length > 0)
		{
			y = Math.Max(y, l.Metro && !bare ? photo && _fields.Count + _picks.Count > 0 ? 90.0 : 74.0 : mac ? Math.Min(52.0, 200.0) - 8.0 : 0.0);
			double first = mac ? 10.0 : l.Eleven && !bare ? 12.0 : 10.0;
			bool began = false;
			void Next(double high)
			{
				y += began ? 8.0 : first;
				began = true;
				_ = high;
			}
			if (_failed.Length > 0 && _fail != null)
			{
				_fail.Word = _failed;
				_fail.Names(_failed);
				Next(18.0);
				_places.Add((_fail, new Rect(keysLeft, y, Math.Min(_fail.Want, keysRight - keysLeft), 18.0)));
				y += 18.0;
			}
			if (!Folded && Offers)
			{
				foreach (NoticesField f in _fields)
				{
					Next(f.High);
					_places.Add((f, new Rect(keysLeft, y, keysRight - keysLeft, f.High)));
					y += f.High;
				}
				List<NoticesKey> row = Row();
				double high = _keys.Count > 0 ? _keys[0].High : 28.0;
				// one choice and its buttons share a row where there is room for both
				bool join = _picks.Count == 1 && !l.Eleven && !tiled && row.Count > 0 && row.Sum(static k => Math.Max(k.Want, 56.0)) + 8.0 * row.Count + Math.Max(96.0, _picks[0].Key.Want) <= keysRight - keysLeft;
				foreach ((NoticeInput _, NoticesKey k) in _picks)
				{
					double ph = tiled ? 32.0 : k.High;
					Next(ph);
					double pw = join ? Math.Min(keysRight - keysLeft - row.Sum(static b => Math.Max(b.Want, 56.0)) - 8.0 * row.Count, Math.Max(96.0, k.Want + 8.0)) : keysRight - keysLeft;
					_places.Add((k, new Rect(keysLeft, y, pw, ph)));
					if (!join)
					{
						y += ph;
					}
				}
				if (row.Count > 0)
				{
					if (tiled)
					{
						// 8.1: a strip under the tile, darker by a shade, with a thin line between two words
						y = Math.Max(y + (_fields.Count + _picks.Count > 0 ? 12.0 : flush ? 0.0 : foot), 90.0);
						Rect strip = new Rect(0.0, y, Wide, 40.0);
						rest.Insert(0, dc => dc.DrawRectangle(StripShade, null, strip));
						double[] share = Widths(row, Wide, 0.0, fill: true);
						double a = 0.0;
						for (int i = 0; i < row.Count; i++)
						{
							double lx = Math.Round(a), b = Math.Round(a + share[i]);
							_places.Add((row[i], new Rect(lx, y, b - lx, 40.0)));
							if (i > 0 && !row[i].Main && !row[i - 1].Main)
							{
								rest.Add(dc => dc.DrawRectangle(l.Line, null, new Rect(lx, strip.Y + 10.0, 1.0, 20.0)));
							}
							a += share[i];
						}
						y += 40.0;
						foot = 0.0;
					}
					else
					{
						if (!join)
						{
							Next(high);
						}
						if ((l.Eleven || bare && !l.Aero) && !join)
						{
							double[] share = Widths(row, keysRight - keysLeft, 8.0, fill: true);
							double from = keysLeft;
							for (int i = 0; i < row.Count; i++)
							{
								double a = Math.Round(from), b = Math.Round(from + share[i]);
								_places.Add((row[i], new Rect(a, y, b - a, high)));
								from += share[i] + 8.0;
							}
						}
						else
						{
							// a Mac: at the right, the one that is meant last; Windows 7: at the right in the order of the program
							// (Windows 7 may use the room under the sign too, before a word is cut)
							double room = keysRight - keysLeft, at = keysRight;
							if (l.Aero && !join && row.Sum(static k => k.Want) + 8.0 * (row.Count - 1) > room)
							{
								room = keysRight - left;
							}
							if (mac)
							{
								row = row.OrderByDescending(static k => k.Main).ToList();   // (the meant one stands at the right end, whatever the program's order)
							}
							double[] share = Widths(row, room, 8.0, fill: false);
							for (int j = 0; j < row.Count; j++)
							{
								int i = mac ? j : row.Count - 1 - j;
								at -= share[i];
								_places.Add((row[i], new Rect(at, y, share[i], high)));
								at -= 8.0;
							}
						}
						y += high;
					}
				}
				if (foot > 0.0)
				{
					foot = mac ? 8.0 : foot;
				}
			}
			else
			{
				foot = Math.Max(8.0, foot - 2.0);
			}
		}
		else if (space && mac && _code == null || flush)
		{
			foot = flush ? 0.0 : 8.0;   // (a picture ends the card: as far from its foot as from its sides)
		}
		y += foot;
		double faceFoot = face == null || hidden ? 0.0 : l.Eleven && !bare ? y0 + 42.0 + 14.0 : bare ? top + 34.0 + 10.0 : 0.0;
		_high = Math.Ceiling(Math.Max(Math.Max(least, y), faceFoot)) + Under * NoticesLook.Edge;
		// --- what only comes with the pointer
		_fadeFrom = -1.0;
		if (Folded && _quick != null && (Offers || _longer) && _over && !hidden)
		{
			bool one = _keys.Count == 1 && _fields.Count == 0 && _picks.Count == 0 && !_longer;
			NoticesKey q = one ? _quickOne ??= One() : _quick;
			if (!one)
			{
				q.Word = Offers ? "Options" : "More";
				q.Names(Offers ? "Options" : "Show more", "Space");
			}
			double qw = Math.Min(q.Want, 140.0), high = Math.Min(20.0, q.High), qy = Front - 7.0 - high;
			_places.Add((q, new Rect(Wide - 7.0 - qw, qy, qw, high)));   // (7: its round end lies in the round corner)
			_fadeFrom = Wide - 7.0 - qw - 10.0;
		}
		if (_expand != null && !l.Folds && _longer)
		{
			_expand.Sign = Open == (l.Eleven && !bare) ? NoticesSign.Down : NoticesSign.Up;
			_expand.Names(Open ? "Show less" : "Show more", "Space");
			if (l.Eleven && !bare)
			{
				_places.Add((_expand, new Rect(_headSigns - 24.0, _places.First(p => p.What == _dots).At.Y, 24.0, 24.0)));
			}
			else if (_over)
			{
				_places.Add((_expand, l.Metro && !bare ? new Rect(Wide - 54.0, 4.0, 24.0, 24.0) : new Rect(Wide - (bare ? 52.0 : 54.0), 6.0, 24.0, 24.0)));
			}
		}
		if (countX >= 0.0 && !Turned)
		{
			Counter(head, Stands, countX, countY + shift);
		}
		// --- the x
		if (mac)
		{
			_close.Word = Under > 0 && Stands > 1 ? "Clear " + NoticesWords.Count(Stands) : "";
			// (with a word it is a capsule as wide as the sign under it: it ends above that)
			_places.Add((_close, _close.Word.Length > 0 ? new Rect(-6.0, -8.0, _close.Want, 18.0) : new Rect(-10.0, -10.0, 28.0, 28.0)));
		}
		else if (!l.Eleven || bare)
		{
			_places.Add((_close, l.Metro && !bare ? new Rect(Wide - 30.0, 2.0, 28.0, 28.0) : l.Aero && !bare ? new Rect(Wide - 30.0, 6.0, 24.0, 24.0) : new Rect(Wide - 28.0, 6.0, 24.0, 24.0)));
		}
		_close.Names(Stands > 1 && Under > 0 ? "Clear these " + Stands : "Clear", "Del");
		Put();
	}

	private double _headSigns;

	private readonly NoticesDraws _time = new NoticesDraws();

	private NoticesKey? _quickOne;

	private bool Below(bool all) => _code != null || N.Progress != null || (!Folded && Offers) || _failed.Length > 0 || all && N.Picture != null;

	// The one button of a program, beside the text and smaller.
	private NoticesKey One()
	{
		NoticesKey of = _keys[0];
		NoticesKey k = new NoticesKey(L, NoticesForm.Small, of.Word, NoticesSign.None, of.Word, () => Do(of.Number)) { Number = of.Number, Main = of.Main, Danger = of.Danger };
		_inside.Children.Add(k);
		return k;
	}

	// At most three in a row: with more of them the third place opens a menu with the rest.
	private List<NoticesKey> Row() => _keys.Count <= 3 ? new List<NoticesKey>(_keys) : new List<NoticesKey> { _keys[0], _keys[1], _more! };

	// Everything gets its place; what has none is not there.
	private void Put()
	{
		if (_time.Parent == null)
		{
			_time.Width = Wide;
			_inside.Children.Add(_time);
		}
		_time.Visibility = L.Eleven && !Bare ? Visibility.Collapsed : Visibility.Visible;
		foreach (UIElement e in _inside.Children)
		{
			if (e is NoticesKey or NoticesField && !_places.Any(p => p.What == e))
			{
				e.Visibility = Visibility.Collapsed;
			}
		}
		foreach ((FrameworkElement what, Rect at) in _places)
		{
			(what.Width, what.Height) = (at.Width, at.Height);
			SetLeft(what, at.X);
			SetTop(what, at.Y);
			what.Visibility = Visibility.Visible;
		}
		// the order of Tab is that of the eye: text, code, fields, buttons, and the x at last
		int i = 0;
		foreach ((FrameworkElement what, Rect _) in _places.Where(p => p.What != _close && p.What != _dots && p.What != _expand).OrderBy(static p => p.At.Y).ThenBy(static p => p.At.X))
		{
			KeyboardNavigation.SetTabIndex(what is NoticesField f ? f.Box : what, i++);
		}
		foreach (NoticesKey? k in new[] { _expand, _dots, _close })
		{
			if (k != null)
			{
				KeyboardNavigation.SetTabIndex(k, i++);
			}
		}
		Signs();
		foreach (NoticesDraws d in new[] { _head, _text, _rest, _time })
		{
			d.Height = _high;
			d.InvalidateVisual();
		}
		if (_fadeFrom > 0.0)
		{
			LinearGradientBrush mask = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(_fadeFrom - 22.0, 0.0), EndPoint = new Point(_fadeFrom, 0.0) };
			mask.GradientStops.Add(new GradientStop(Colors.Black, 0.0));
			mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1.0));
			mask.Freeze();
			_text.OpacityMask = mask;
		}
		else
		{
			_text.OpacityMask = null;
		}
	}

	// The x, and the time where the x comes in its place.
	private void Signs()
	{
		bool always = L.Eleven && !Bare || L.Aero && !Bare, show = always || _over;
		_close.Visibility = show ? Visibility.Visible : Visibility.Hidden;
		_time.Opacity = show && !always && !L.Mac || Turned ? 0.0 : 1.0;
	}

	// The sign for more text stands where time and number are, while the pointer is on the card.
	private bool Turned => !(L.Eleven && !Bare) && _expand != null && _places.Any(p => p.What == _expand);

	// How wide each button of a row is: all the same where every word has room, otherwise by its word. Before a word is cut, all lose a
	// little at their sides, and then the longest ones give.
	private static double[] Widths(List<NoticesKey> row, double room, double gap, bool fill)
	{
		double free = room - gap * (row.Count - 1);
		double[] w = row.Select(static k => Math.Max(k.Want, 56.0)).ToArray();
		double sum = w.Sum();
		if (fill && w.All(x => x <= free / row.Count))
		{
			return w.Select(_ => free / row.Count).ToArray();
		}
		if (sum <= free)
		{
			return fill ? w.Select(x => x + (free - sum) / row.Count).ToArray() : w;
		}
		double give = Math.Min(2.0 * NoticesKey.Tight, (sum - free) / row.Count);
		w = w.Select(x => x - give).ToArray();
		while (w.Sum() > free + 0.5)
		{
			double most = w.Max(), next = w.Where(x => x < most - 0.01).DefaultIfEmpty(0.0).Max();
			int n = w.Count(x => x >= most - 0.01);
			double down = Math.Max(next, most - (w.Sum() - free) / n);
			w = w.Select(x => x >= most - 0.01 ? down : x).ToArray();
		}
		return fill ? w : w.Select(Math.Floor).ToArray();
	}

	// --- drawing --------------------------------------------------------------------------------------------------------------------

	private static readonly Brush StripShade = NoticesLook.Solid(Color.FromArgb(0x29, 0, 0, 0));

	private double Counter(List<Action<DrawingContext>> to, int n, double x, double y, bool measure = false)
	{
		if (n < 2)
		{
			return 0.0;
		}
		OneLine l = new OneLine(NoticesWords.Count(n), L.Strong, 10.5, L.CountInk, 1.0);
		double w = Math.Max(16.0, Math.Ceiling(l.Width) + 10.0);
		if (!measure)
		{
			double r = L.Metro || L.High ? 0.0 : L.Aero ? 8.0 : 8.0;
			to.Add(dc =>
			{
				dc.DrawRoundedRectangle(L.CountBack, null, new Rect(x, y, w, 16.0), r, r);
				l.Draw(dc, x + (w - l.Width) / 2.0, y + (16.0 - l.Height) / 2.0);
			});
		}
		return w;
	}

	private static void Image(DrawingContext dc, ImageSource image, Rect to, Rect round, double r, Rect clip)
	{
		// filled from its middle, nothing is stretched
		double k = Math.Max(to.Width / Math.Max(1.0, image.Width), to.Height / Math.Max(1.0, image.Height)), w = image.Width * k, h = image.Height * k;
		dc.PushClip(new RectangleGeometry(clip));
		dc.PushClip(new RectangleGeometry(round, r, r));
		dc.DrawImage(image, new Rect(to.X + (to.Width - w) / 2.0, to.Y + (to.Height - h) / 2.0, w, h));
		dc.Pop();
		dc.Pop();
	}

	private void Face(DrawingContext dc, NoticePicture face, Rect at, bool badge = true)
	{
		double r = face.Round ? at.Width / 2.0 : L.Kind switch { StyleKind.Mac => 7.5, StyleKind.Windows81 => 0.0, _ => 4.0 };
		Image(dc, face.Image, at, at, r, at);
		dc.DrawRoundedRectangle(null, FaceEdge, new Rect(at.X + 0.5, at.Y + 0.5, at.Width - 1.0, at.Height - 1.0), r - 0.5, r - 0.5);
		if (badge && N.Icon != null && !L.Eleven)
		{
			Icon(dc, new Rect(at.Right - 12.0, at.Bottom - 12.0, 14.0, 14.0));
		}
	}

	private static readonly Pen FaceEdge = Edge_();

	private static Pen Edge_()
	{
		Pen p = new Pen(NoticesLook.Solid(Color.FromArgb(0x24, 0, 0, 0)), 1.0);
		p.Freeze();
		return p;
	}

	private void Icon(DrawingContext dc, Rect at) => Icon(dc, L, N.Kind is NoticeKind.Shell or NoticeKind.Summary && N.Icon == null ? null : N.Icon, NoticesWords.Clean(N.Name), N.Kind is NoticeKind.Shell or NoticeKind.Summary, at);

	// The program's own sign; without one a plate with its first letter, for our own words a bell.
	internal static void Icon(DrawingContext dc, NoticesLook l, ImageSource? icon, string name, bool ours, Rect at)
	{
		if (icon != null)
		{
			double k = Math.Min(at.Width / Math.Max(1.0, icon.Width), at.Height / Math.Max(1.0, icon.Height)), w = icon.Width * k, h = icon.Height * k;
			dc.DrawImage(icon, new Rect(at.X + (at.Width - w) / 2.0, at.Y + (at.Height - h) / 2.0, w, h));
			return;
		}
		double r = l.Kind switch { StyleKind.Mac => at.Width * 0.235, StyleKind.Windows81 => 0.0, _ => at.Width > 20.0 ? 4.0 : 3.0 };
		int pick = 0;
		foreach (char c in name)
		{
			pick = (pick * 31 + c) & 0xFFFF;
		}
		Brush plate = l.High ? SystemColors.HighlightBrush : l.Tiled ? TilePlate : ours ? l.Main : Letters[pick % Letters.Length];
		dc.DrawRoundedRectangle(plate, null, at, r, r);
		if (ours)
		{
			NoticesSigns.Draw(dc, NoticesSign.Bell, new Point(at.X + at.Width / 2.0, at.Y + at.Height / 2.0), Brushes.White, at.Width / 24.0);
			return;
		}
		string letter = name.FirstOrDefault(char.IsLetterOrDigit) is char f && f != '\0' ? char.ToUpper(f, System.Globalization.CultureInfo.CurrentCulture).ToString() : "?";
		OneLine t = new OneLine(letter, l.Strong, Math.Round(at.Width * 0.47), Brushes.White, 1.0);
		t.Draw(dc, at.X + (at.Width - t.Width) / 2.0, at.Y + (at.Height - t.Height) / 2.0);
	}

	private static readonly Brush TilePlate = NoticesLook.Solid(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));

	private static readonly Brush[] Letters = new[] { 0x7D5E49, 0x6B6080, 0x566B52, 0x8A5250, 0x4F6078, 0x806A3A }.Select(static c => (Brush)NoticesLook.Solid(NoticesLook.Hex(c))).ToArray();

	private void Back(DrawingContext dc) => L.Back(dc, new Rect(0.0, 0.0, Wide, Math.Max(8.0, _tall.Value - Under * NoticesLook.Edge)), _old ?? _glass, L.Tiled ? _tile ??= L.Tile(N.Icon) : null, Under, Bare, -1.0, _old == null ? null : _glass, _fresh);

	private void Light(DrawingContext dc)
	{
		double h = Math.Max(8.0, _tall.Value - Under * NoticesLook.Edge), r = Bare && L.Eleven ? 4.0 : L.Round;
		Rect at = L.Aero && !Bare ? new Rect(5.0, 5.0, Wide - 10.0, h - 10.0) : new Rect(0.0, 0.0, Wide, h);
		dc.DrawRoundedRectangle(L.Tiled ? L.PlateOver : L.Plate, null, at, L.Aero ? 2.0 : r, L.Aero ? 2.0 : r);
	}

	private void Ring(DrawingContext dc)
	{
		double h = Math.Max(8.0, _tall.Value - Under * NoticesLook.Edge), r = Bare && L.Eleven ? 4.0 : L.Round;
		dc.DrawRoundedRectangle(null, new Pen(L.High ? SystemColors.HighlightBrush : L.Ink, 2.0), new Rect(2.0, 2.0, Wide - 4.0, h - 4.0), Math.Max(0.0, r - 2.0), Math.Max(0.0, r - 2.0));
	}

	// --- glass ---------------------------------------------------------------------------------------------------------------------

	private ImageBrush? _glass, _old;

	private double _fresh = 1.0;   // how far the new picture has come over the old one

	internal ImageSource? QaGlass => _glass?.ImageSource;

	private readonly TranslateTransform _behind = new TranslateTransform();

	// The picture of what lies behind the whole column stands still, and the card is a window that moves over it. soft: it comes over the one before.
	internal void Glass(ImageSource? picture, Rect whole, bool soft = false)
	{
		_old = soft && picture != null && Motion.Enabled && Motion.Mode != MotionMode.Reduced ? _glass : null;
		_fresh = _old == null ? 1.0 : 0.0;
		_glass = picture == null ? null : new ImageBrush(picture) { ViewportUnits = BrushMappingMode.Absolute, Viewport = whole, Stretch = Stretch.Fill, Transform = _behind };
		_body.InvalidateVisual();
		if (_old != null)
		{
			Home.Move();
		}
	}

	// right, down: where the origin of its surroundings lies in the window.
	internal void At(double x, double y, double right = 0.0, double down = 0.0)
	{
		(Place.X, Place.Y) = (x, y);
		(_behind.X, _behind.Y) = (-x - right, -y - down);
	}

	// --- movement ------------------------------------------------------------------------------------------------------------------

	private readonly Spring _tall = new Spring(0.0, 0.17 * Slow, 1.0, 0.3), _press = new Spring(1.0, 0.15 * Slow, 1.0, 0.0002);

	private Spring? _release;

	internal static double Slow => Motion.Mode == MotionMode.Authentic ? 1.25 : 1.0;

	internal double Tall => _tall.Value;

	private double _light, _new = 1.0;

	private bool _lights;

	// The next moment of everything that moves in it. False: it stands still.
	internal bool Step(double dt)
	{
		bool more = false;
		if (!_tall.Resting)
		{
			more |= _tall.Step(dt);
			Fit();
		}
		Spring s = _release ?? _press;
		if (!s.Resting)
		{
			more |= s.Step(dt);
			_size.ScaleX = _size.ScaleY = s.Value;
		}
		double to = _pressed && !_drags ? 1.0 : _over && !L.High ? 0.42 : 0.0;
		if (_light != to)
		{
			_light = to > _light || !Motion.Enabled ? to : Math.Max(to, _light - dt / 0.18);   // (at once when it comes, slowly when it goes)
			_lit.Opacity = _light;
			more |= _light != to;
		}
		if (_new < 1.0 || _ghosts.Count > 0)
		{
			_new = Math.Min(1.0, _new + dt / 0.12);
			_head.Opacity = _text.Opacity = _rest.Opacity = _new;
			for (int i = _ghosts.Count - 1; i >= 0; i--)
			{
				_ghosts[i].Opacity -= dt / 0.10;
				if (_ghosts[i].Opacity <= 0.0)
				{
					_inside.Children.Remove(_ghosts[i]);
					_ghosts.RemoveAt(i);
				}
			}
			more |= _new < 1.0 || _ghosts.Count > 0;
		}
		if (_old != null)
		{
			_fresh = Math.Min(1.0, _fresh + dt / 0.12);
			if (_fresh >= 1.0)
			{
				_old = null;
			}
			_body.InvalidateVisual();
			more |= _old != null;
		}
		_lights = more;
		return more;
	}

	internal bool Moves => _lights;

	// Body, light, ring and what may be seen of the inside follow the height of this moment.
	private void Fit()
	{
		double h = _tall.Value;
		Height = h;
		_body.Height = _lit.Height = _ring.Height = h;
		_body.InvalidateVisual();
		_lit.InvalidateVisual();
		if (_ring.Visibility == Visibility.Visible)
		{
			_ring.InvalidateVisual();
		}
		_size.CenterX = Wide / 2.0;
		_size.CenterY = h / 2.0;
		double front = Math.Max(0.0, h - Under * NoticesLook.Edge);
		_inside.Clip = _tall.Resting && Math.Abs(h - _high) < 0.5 ? null : new RectangleGeometry(new Rect(0.0, 0.0, Wide, front), L.Round, L.Round);
	}

	// Laid out anew, for other words, an open form or the pointer.
	private void Redo(Swap how)
	{
		if (how == Swap.Words && Motion.Enabled && IsLoaded)
		{
			foreach (NoticesDraws d in new[] { _head, _text, _rest })
			{
				_ghosts.Add(d);
			}
			(_head, _text, _rest) = (new NoticesDraws(), new NoticesDraws(), new NoticesDraws());
			_inside.Children.Insert(0, _head);
			_inside.Children.Insert(0, _rest);
			_inside.Children.Insert(0, _text);
			_new = 0.0;
			_head.Opacity = _text.Opacity = _rest.Opacity = 0.0;
		}
		double before = _high;
		if (_quickOne != null)
		{
			_inside.Children.Remove(_quickOne);
			_quickOne = null;
		}
		Lay();
		if (_high != before)
		{
			_tall.Target = _high;
			if (!Motion.Enabled || !IsLoaded)
			{
				_tall.Jump(_high);
			}
			Fit();
			Home.Grown(this);
		}
		Home.Move();
	}

	// It was cleared: a little smaller while it fades.
	internal void Shrink()
	{
		_release = new Spring(_release?.Value ?? _press.Value, 0.16 * Slow, 1.0, 0.0002) { Target = 0.96 };
		Home.Move();
	}

	// --- pointer ------------------------------------------------------------------------------------------------------------------

	private bool _over, _pressed, _drags;

	internal bool IsDragged;

	internal bool Over => _over;

	internal bool Pressed => _pressed;

	// The pointer or the keyboard is on it: its signs come, hidden words show.
	internal void Look_(bool on)
	{
		if (_over == on)
		{
			return;
		}
		_over = on;
		if (N.Hide && !Open)
		{
			Redo(Swap.Words);
		}
		else
		{
			double h = _high;
			if (_quickOne != null)
			{
				_inside.Children.Remove(_quickOne);
				_quickOne = null;
			}
			Lay();
			if (h != _high)
			{
				Home.Grown(this);
			}
		}
		Home.Move();
	}

	// The pointer is on it because somebody has put it there.
	private bool Pointed => IsMouseOver && Home.Points;

	protected override void OnMouseEnter(MouseEventArgs e)
	{
		base.OnMouseEnter(e);
		if (Home.Points)
		{
			Look_(true);
		}
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		if (!_pressed && !_menu && !IsKeyboardFocusWithin)
		{
			Look_(false);
		}
	}

	private Point _from;

	private double _slack;   // what the hand had moved before the card followed

	private readonly Queue<(long At, double X)> _trail = new Queue<(long, double)>();

	// Nobody meant this press: then none of its buttons, its x or its field gets it either.
	protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		base.OnPreviewMouseLeftButtonDown(e);
		if (!Home.Press(this))
		{
			e.Handled = true;
		}
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonDown(e);
		if (e.Handled)
		{
			return;
		}
		e.Handled = true;
		_from = e.GetPosition(Parent as IInputElement ?? this);
		_trail.Clear();
		PressDown();
		CaptureMouse();
	}

	internal void PressDown()
	{
		(_pressed, _drags) = (true, false);
		Home.Grab(this, true);
		if (Motion.AllowPress && Motion.AllowScale && (L.Mac || L.Metro) && !InList)
		{
			Spring s = _release ?? _press;
			_press.Value = s.Value;
			_press.Speed = s.Speed;
			_press.Target = L.Mac ? 0.985 : 0.975;
			_release = null;
		}
		Home.Move();
	}

	private void PressUp()
	{
		_pressed = false;
		if (_press.Value != 1.0 || _press.Target != 1.0)
		{
			_release = new Spring(_press.Value, 0.28 * Slow, 0.75, 0.0002) { Speed = _press.Speed, Target = 1.0 };
			_press.Jump(1.0);
		}
		Home.Move();
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		if (!_pressed)
		{
			if (!_over && Home.Points)
			{
				Look_(true);
			}
			return;
		}
		Pull(e.GetPosition(Parent as IInputElement ?? this).X - _from.X, e.StylusDevice != null ? 10.0 : 6.0);
	}

	// x: how far the hand is from where it came down. The card begins to follow from where it lies, without a jump.
	internal void Pull(double x, double threshold)
	{
		long now = Environment.TickCount64;
		_trail.Enqueue((now, x));
		while (_trail.Count > 2 && now - _trail.Peek().At > 90)
		{
			_trail.Dequeue();
		}
		if (!_drags && Math.Abs(x) > threshold && Home.Drag(this, x - Math.Sign(x) * threshold, 0.0, end: false))
		{
			_slack = Math.Sign(x) * threshold;
			_drags = true;
			PressUp();
			_pressed = true;
		}
		else if (_drags)
		{
			Home.Drag(this, x - _slack, 0.0, end: false);
		}
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		if (!_pressed)
		{
			return;
		}
		e.Handled = true;
		Point at = e.GetPosition(Parent as IInputElement ?? this);
		bool drags = _drags, on = new Rect(Place.X, Place.Y, Wide, Front).Contains(at);
		double speed = 0.0;
		if (drags && _trail.Count > 1)
		{
			(long At, double X) a = _trail.Peek(), b = _trail.Last();
			speed = b.At > a.At && Environment.TickCount64 - b.At < 60 ? (b.X - a.X) / ((b.At - a.At) / 1000.0) : 0.0;
		}
		_drags = false;
		PressUp();
		ReleaseMouseCapture();
		if (drags)
		{
			Home.Drag(this, at.X - _from.X - _slack, speed, end: true);
		}
		else
		{
			Home.Grab(this, false);
			if (on)
			{
				Home.Click(this);
			}
		}
		if (!IsMouseOver && !IsKeyboardFocusWithin)
		{
			Look_(false);
		}
	}

	protected override void OnLostMouseCapture(MouseEventArgs e)
	{
		base.OnLostMouseCapture(e);
		if (_pressed)
		{
			_drags = false;
			PressUp();
			Home.Grab(this, false);
		}
	}

	protected override void OnMouseUp(MouseButtonEventArgs e)
	{
		base.OnMouseUp(e);
		if (e.ChangedButton == MouseButton.Middle)
		{
			e.Handled = true;
			if (Home.Press(this))
			{
				Home.Clear(this);
			}
		}
		else if (e.ChangedButton == MouseButton.Right)
		{
			e.Handled = true;
			Menu(null);
		}
	}

	// --- keyboard ------------------------------------------------------------------------------------------------------------------

	protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnIsKeyboardFocusWithinChanged(e);
		Look_(IsKeyboardFocusWithin || Pointed || _menu);
	}

	protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnPropertyChanged(e);
		if (e.Property == IsKeyboardFocusedProperty)
		{
			ShowRing(IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice);
		}
	}

	internal void ShowRing(bool on)
	{
		_ring.Visibility = on ? Visibility.Visible : Visibility.Hidden;
		_ring.InvalidateVisual();
	}

	// What the card itself does with a key; the way from card to card is its home's.
	internal bool Key_(Key key, ModifierKeys with)
	{
		switch (key)
		{
		case Key.Enter when with == 0:
			Home.Click(this);
			return true;
		case Key.Space when with == 0:
			if (Offers || _longer)
			{
				Unfold(!Open);
			}
			return true;
		case Key.C when with == ModifierKeys.Control:
			if (_code != null)
			{
				CopyCode();
			}
			else
			{
				Copy();
			}
			return true;
		case Key.Delete when with == 0:
			Home.Clear(this);
			return true;
		case Key.Apps:
		case Key.F10 when with == ModifierKeys.Shift:
			Menu(this);
			return true;
		}
		return false;
	}

	// --- what can be done with it ---------------------------------------------------------------------------------------------------

	internal void Unfold(bool on)
	{
		if (Open != on)
		{
			Open = on;
			Redo(Swap.More);
		}
	}

	internal bool CanUnfold => Offers && L.Folds || _longer;

	private bool _works;

	// A click on the card (-1) or on one of its buttons. The engine is asked from within the click itself: only then may the other
	// program come to the front.
	internal async void Do(int button)
	{
		if (_works)
		{
			return;
		}
		if (N.Kind == NoticeKind.Summary)
		{
			if (button == 1)
			{
				Home.PutAway(this);
			}
			else
			{
				Home.ShowList();
			}
			return;
		}
		Dictionary<string, string> answers = new Dictionary<string, string>();
		foreach (NoticesField f in _fields)
		{
			answers[f.Input.Id] = f.Words;
		}
		foreach ((NoticeInput input, NoticesKey _) in _picks)
		{
			answers[input.Id] = _picked.GetValueOrDefault(input.Id, input.Value);
		}
		Task<NoticeDone> doing = Notices.Engine.Open(N, button, answers);
		NoticeDone done;
		if (doing.IsCompleted)
		{
			done = doing.Result;
		}
		else
		{
			_works = true;
			NoticesKey? k = button < 0 ? null : _keys.FirstOrDefault(x => x.Number == button) ?? _fields.Select(static f => f.Send).FirstOrDefault(static s => s != null);
			if (k != null)
			{
				k.Busy = true;
			}
			Home.Hold(this, true);
			try
			{
				done = await doing;
			}
			catch (Exception ex)
			{
				Logger.Log("Notices: open: " + ex.GetType().Name);
				done = NoticeDone.Failed;
			}
			_works = false;
			if (k != null)
			{
				k.Busy = false;
			}
			Home.Hold(this, false);
		}
		if (done == NoticeDone.Failed)
		{
			string program = Short(NoticesWords.Clean(N.Name));
			_again = null;
			_failed = button >= 0 && (_fields.Count > 0 || _picks.Count > 0) ? "Could not send. Open " + program : button >= 0 ? "That did not work. Open " + program : "Could not open it. Try again";
			if (L.Folds)
			{
				Open = Open || _fields.Count > 0;
			}
			Redo(Swap.None);
			NoticesSay.Out(this, _failed, N.Id);
			return;
		}
		NoticesDrafts.Drop(N);
		Home.Done(this);
	}

	private static string Short(string program) => program.Length > 24 ? program.Substring(0, 23).TrimEnd() + "\u2026" : program;

	private void MoreButtons()
	{
		if (_more != null)
		{
			Pop(_more, _keys.Skip(2).Select(k => (object)TaskbarContextMenu.Leaf(NoticesMenu.Safe(k.Word), () => Do(k.Number))));
		}
	}

	private void Picked(NoticeInput input, NoticesKey k)
	{
		string now = _picked.GetValueOrDefault(input.Id, input.Value), words = NoticesWords.Clean(input.Choices?.FirstOrDefault(c => c.Id == now)?.Words ?? now), what = NoticesWords.Clean(input.Title);
		k.Word = words;
		k.Names(what.Length > 0 ? what + ": " + words : words.Length > 0 ? "Chosen: " + words : "Choose");
	}

	private void Choose(NoticeInput input, NoticesKey k)
	{
		string now = _picked.GetValueOrDefault(input.Id, input.Value);
		Pop(k, input.Choices!.Select(c => (object)TaskbarContextMenu.Choice(NoticesMenu.Safe(NoticesWords.Clean(c.Words)), c.Id == now, delegate
		{
			_picked[input.Id] = c.Id;
			NoticesDrafts.Keep(N, input.Id, c.Id, Plain(input));
			Picked(input, k);
		})));
	}

	private bool _menu;

	internal bool HasMenu => _menu;

	// at: below this part; null: where the pointer is.
	internal void Menu(FrameworkElement? at) => Pop(at, NoticesMenu.Of(this));

	private void Pop(FrameworkElement? at, IEnumerable<object> rows)
	{
		ContextMenu m = NoticesMenu.Make(rows);
		if (at != null)
		{
			(m.PlacementTarget, m.Placement, m.VerticalOffset) = (at, System.Windows.Controls.Primitives.PlacementMode.Bottom, 4.0);
		}
		else
		{
			m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
		}
		_menu = true;
		Home.Hold(this, true);
		m.Closed += delegate
		{
			_menu = false;
			Home.Hold(this, false);
			if (!IsMouseOver && !IsKeyboardFocusWithin)
			{
				Look_(false);
			}
		};
		QaMenu = m;
		if (!SettingsStore.ReadOnlyDiagnostics)
		{
			m.IsOpen = true;
		}
	}

	internal ContextMenu? QaMenu;

	private bool _copied;

	internal async void CopyCode()
	{
		if (_copied || _code == null)
		{
			return;
		}
		_copied = true;
		if (!await NoticesMenu.ToClipboard(N.CodeToCopy, secret: true))
		{
			_copied = false;
			NotCopied(CopyCode);
			return;
		}
		if (_again == CopyCode)
		{
			(_failed, _again) = ("", null);
		}
		Redo(Swap.None);
		NoticesSay.Out(this, "Copied", N.Id);
		DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200.0) };
		t.Tick += delegate
		{
			t.Stop();
			_copied = false;
			if (InList)
			{
				Redo(Swap.None);
			}
			else
			{
				Home.PutAway(this);
			}
		};
		t.Start();
	}

	internal async void Copy()
	{
		if (!await NoticesMenu.ToClipboard(string.Join("\r\n", new[] { NoticesWords.Title(N) }.Concat(NoticesWords.Lines(N))), secret: false))
		{
			NotCopied(Copy);
		}
		else if (_again == Copy)
		{
			(_failed, _again) = ("", null);
			Redo(Swap.None);
		}
	}

	// Another program holds the clipboard: the card stays, and says so.
	private void NotCopied(Action again)
	{
		(_failed, _again) = ("Could not copy. Try again", again);
		Redo(Swap.None);
		NoticesSay.Out(this, _failed, N.Id);
	}

	// --- screen reader ------------------------------------------------------------------------------------------------------------

	protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

	private sealed class Peer : FrameworkElementAutomationPeer, IInvokeProvider, IExpandCollapseProvider
	{
		private readonly NoticesCard _c;

		internal Peer(NoticesCard c) : base(c) => _c = c;

		protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

		protected override string GetClassNameCore() => "Notification";

		protected override string GetNameCore() => NoticesWords.Say(_c.N with { Hide = _c.N.Hide && !_c._over }) + (_c.Under > 0 ? " " + _c.Stands + " notifications." : "") + (_c.InList ? " " + NoticesTime.When(_c.N.Shown ?? _c.N.When, DateTimeOffset.Now) + "." : "");

		protected override string GetHelpTextCore() => NoticesWords.Open(_c.N);

		protected override bool IsControlElementCore() => true;

		protected override bool IsContentElementCore() => true;

		public override object? GetPattern(PatternInterface p) => p == PatternInterface.Invoke || p == PatternInterface.ExpandCollapse && _c.CanUnfold ? this : base.GetPattern(p);

		public void Invoke() => _c.Dispatcher.BeginInvoke(() => _c.Home.Click(_c));

		public void Expand() => _c.Dispatcher.BeginInvoke(() => _c.Unfold(true));

		public void Collapse() => _c.Dispatcher.BeginInvoke(() => _c.Unfold(false));

		public ExpandCollapseState ExpandCollapseState => _c.Open ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
	}

	// --- diagnostics --------------------------------------------------------------------------------------------------------------

	internal IEnumerable<(FrameworkElement What, Rect At)> QaPlaces => _places.Where(static p => p.What.Visibility == Visibility.Visible);

	internal IReadOnlyList<NoticesField> QaFields => _fields;

	internal IReadOnlyList<NoticesKey> QaKeys => _keys;

	internal NoticesKey QaClose => _close;

	internal string QaFailed => _failed;

	internal string QaWho { get; private set; } = "";

	internal double QaTitle { get; private set; }

	internal void QaSettle()
	{
		_tall.Jump(_high);
		Fit();
		_press.Jump(1.0);
		_release = null;
		_size.ScaleX = _size.ScaleY = 1.0;
		for (int i = 0; i < 40 && Step(0.05); i++)
		{
		}
	}
}

// Words for the screen reader, which hears of it although the keyboard is elsewhere.
internal static class NoticesSay
{
	internal static readonly List<string> Qa = new List<string>();

	internal static void Out(FrameworkElement from, string words, string id, bool important = false)
	{
		Window? w = Window.GetWindow(from);
		if (w == null || new System.Windows.Interop.WindowInteropHelper(w).Handle == 0)
		{
			return;   // (a window that is not there yet is heard by nobody: whoever makes it says it later)
		}
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			Qa.Add(words);
		}
		if (!AutomationPeer.ListenerExists(AutomationEvents.Notification) && !AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
		{
			return;
		}
		UIElementAutomationPeer.CreatePeerForElement(w)?.RaiseNotificationEvent(AutomationNotificationKind.ItemAdded, important ? AutomationNotificationProcessing.ImportantAll : AutomationNotificationProcessing.All, words, id);
	}
}

// The card's own menu, in the menus of the style.
internal static class NoticesMenu
{
	internal static string Safe(string words) => (words.Length > 60 ? words.Substring(0, 59).TrimEnd() + "\u2026" : words).Replace("_", "__", StringComparison.Ordinal);

	internal static ContextMenu Make(IEnumerable<object> rows)
	{
		ContextMenu m = new ContextMenu();
		if (Application.Current?.TryFindResource("Win81ContextMenu") is Style s)
		{
			m.Style = s;
		}
		foreach (object r in rows)
		{
			if (r is Separator && (m.Items.Count == 0 || m.Items[^1] is Separator))
			{
				continue;
			}
			m.Items.Add(r);
		}
		if (m.Items.Count > 0 && m.Items[^1] is Separator)
		{
			m.Items.RemoveAt(m.Items.Count - 1);
		}
		TaskbarContextMenu.ApplyTheme(m);
		return m;
	}

	internal static IEnumerable<object> Of(NoticesCard c)
	{
		Notice n = c.N;
		NoticesEngine e = Notices.Engine;
		DateTimeOffset now = DateTimeOffset.Now;
		yield return TaskbarContextMenu.Leaf(Safe(NoticesWords.Open(n)), () => c.Do(-1));
		if (n.Answers)
		{
			for (int i = 0; i < n.Buttons.Count; i++)
			{
				if (n.Buttons[i].InMenu)
				{
					int at = i;
					yield return TaskbarContextMenu.Leaf(Safe(NoticesWords.Clean(n.Buttons[i].Words)), () => c.Do(at));
				}
			}
		}
		if (n.Kind is NoticeKind.Program or NoticeKind.Balloon)
		{
			yield return TaskbarContextMenu.Sep();
			if (n.CanRemind)
			{
				yield return TaskbarContextMenu.Sub("Remind me", NoticesTime.Later(now).Select(l => (object)TaskbarContextMenu.Leaf(l.Words, () => Remind(c, l.At))).ToArray());
			}
			if (n.Chat.Length > 0)
			{
				yield return TaskbarContextMenu.Sub("Mute this chat", Mute("For an hour", now.AddHours(1.0)), Mute("Until tomorrow", NoticesTime.At(now, 1, 8)), Mute("Until I turn it on", null));
			}
			yield return TaskbarContextMenu.Check("Always let " + Safe(NoticesWords.Clean(n.Name)) + " through", e.LetsThrough(n.Program), on => e.LetThrough(n.Program, on));
			yield return TaskbarContextMenu.Sep();
			yield return TaskbarContextMenu.Leaf("Copy the text", c.Copy);
			yield return TaskbarContextMenu.Leaf("Notifications of " + Safe(NoticesWords.Clean(n.Name)) + "...", () => NoticesSurface.OpenPage("notifications/programs"));
		}
		yield return TaskbarContextMenu.Sep();
		yield return TaskbarContextMenu.Leaf(c.Stands > 1 && c.Under > 0 ? "Clear these " + c.Stands : "Clear", () => c.Home.Clear(c));

		object Mute(string words, DateTimeOffset? until) => TaskbarContextMenu.Leaf(words, delegate
		{
			e.Mute(n, until);
			c.Home.PutAway(c);
		});
	}

	private static async void Remind(NoticesCard c, DateTimeOffset at)
	{
		bool taken;
		try
		{
			taken = await Notices.Engine.Remind(c.N, at);
		}
		catch (Exception ex)
		{
			Logger.Log("Notices: remind: " + ex.GetType().Name);
			taken = false;
		}
		if (taken)
		{
			c.Home.Done(c);
		}
	}

	internal static string QaClipboard = "";

	internal static bool QaHeld;   // (another program has the clipboard)

	// secret: a one-time code stays out of the clipboard history and off other devices. False: another program held the clipboard all the time; it is
	// asked for a few times, and never waited for with the screen standing still.
	internal static async Task<bool> ToClipboard(string words, bool secret)
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			QaClipboard = QaHeld ? QaClipboard : (secret ? "secret " : "") + words;
			return !QaHeld;
		}
		for (int i = 0; !OpenClipboard(0); i++)
		{
			if (i == 8)
			{
				Logger.Log("Notices: clipboard: held by another program");
				return false;
			}
			await Task.Delay(50);
		}
		CloseClipboard();
		try
		{
			DataObject d = new DataObject();
			d.SetText(words);
			if (secret)
			{
				d.SetData("ExcludeClipboardContentFromMonitorProcessing", new System.IO.MemoryStream(new byte[4]));
				d.SetData("CanIncludeInClipboardHistory", new System.IO.MemoryStream(new byte[4]));
				d.SetData("CanUploadToCloudClipboard", new System.IO.MemoryStream(new byte[4]));
			}
			Clipboard.SetDataObject(d, copy: true);
			return true;
		}
		catch (Exception ex)
		{
			Logger.Log("Notices: clipboard: " + ex.GetType().Name);
			return false;
		}
	}

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern bool OpenClipboard(nint window);

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern bool CloseClipboard();
}
