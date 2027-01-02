#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// The parts of a card that can be pressed or written in. They draw themselves, in the same hand as the card around them.

// A layer that only draws: what stands in "What", one after the other.
internal sealed class NoticesDraws : FrameworkElement
{
	internal readonly List<Action<DrawingContext>> What = new List<Action<DrawingContext>>();

	internal NoticesDraws(bool hit = false)
	{
		IsHitTestVisible = hit;
		RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
	}

	protected override void OnRender(DrawingContext dc)
	{
		foreach (Action<DrawingContext> a in What)
		{
			a(dc);
		}
	}
}

internal enum NoticesForm
{
	Key,     // a button of the program
	Small,   // one beside the text
	Sign,    // only a sign, its plate comes with the pointer
	Close,   // ... and the one that clears
	Send,    // the round one in an answer field
	Link     // only words
}

internal sealed class NoticesKey : Button
{
	private readonly NoticesLook _l;

	private readonly NoticesForm _form;

	private string _word;

	private OneLine? _line;

	private double _room = -1.0;

	internal NoticesSign Sign;

	internal bool Main, Danger, LeftWords;

	internal int Number = -1;   // which button of the notice it is

	internal NoticesKey(NoticesLook l, NoticesForm form, string word, NoticesSign sign, string name, Action act, string? key = null)
	{
		(_l, _form, _word, Sign) = (l, form, word, sign);
		(OverridesDefaultStyle, Style, FocusVisualStyle, SnapsToDevicePixels, Focusable) = (true, null, null, true, true);
		Names(name, key);
		Click += (_, e) => { e.Handled = true; if (!Busy) { act(); } };
	}

	internal void Names(string name, string? key = null)
	{
		AutomationProperties.SetName(this, name);
		ToolTip = key == null ? name : name + " (" + key + ")";
	}

	internal string Word
	{
		get => _word;
		set
		{
			if (_word != value)
			{
				(_word, _line) = (value, null);
				InvalidateVisual();
			}
		}
	}

	// How high it is in this style, and how wide it wants to be.
	internal double High => _form switch
	{
		NoticesForm.Key => _l.Kind switch { StyleKind.Mac => 28.0, StyleKind.Windows11 => 32.0, StyleKind.Windows81 => _l.Tiled ? 40.0 : 28.0, _ => 24.0 },
		NoticesForm.Small => _l.Kind switch { StyleKind.Mac => 22.0, StyleKind.Windows11 => 26.0, StyleKind.Windows81 => 26.0, _ => 24.0 },
		NoticesForm.Send => _l.Mac ? 24.0 : _l.Aero ? 22.0 : 28.0,
		NoticesForm.Link => 18.0,
		_ => 24.0
	};

	private double Size => _form == NoticesForm.Small && !_l.Eleven ? _l.Mac ? 11.5 : 12.0 : _form == NoticesForm.Close ? 11.0 : _l.Kind switch { StyleKind.Windows11 => 13.5, StyleKind.Windows7 => 12.0, _ => 13.0 };

	internal const double Tight = 4.0;   // what a button may lose at each side before its word is cut

	private double Side => _form switch { NoticesForm.Link => 0.0, NoticesForm.Small => _l.Mac ? 10.0 : 12.0, NoticesForm.Close => 9.0, _ => 14.0 };

	internal double Want
	{
		get
		{
			if (_form is NoticesForm.Sign or NoticesForm.Send || _form == NoticesForm.Close && _word.Length == 0)
			{
				return High;
			}
			return Math.Ceiling(Line(0.0).Width) + 2.0 * Side + (Sign != NoticesSign.None && _word.Length > 0 ? 14.0 : 0.0);
		}
	}

	private OneLine Line(double room)
	{
		if (_line == null || _room != room)
		{
			Brush ink = _form == NoticesForm.Link ? _l.Danger : Danger ? _l.Danger : Main ? MainInk : _l.Ink;
			_line = new OneLine(_word, _form == NoticesForm.Small && _l.Mac || Main || _l.Tiled && _form == NoticesForm.Key ? _l.Strong : _l.Face, Size, ink, 1.0, room);
			_room = room;
		}
		return _line;
	}

	// On a coloured tile the accent of the system would be one colour too many, or the same: the meant button is white there.
	private Brush MainInk => _l.Tiled ? SendDark : _l.MainInk;

	private bool _busy;

	private double _turn, _since;

	// The program is working on it: a ring turns until it has answered. It only comes when that takes a moment.
	internal bool Busy
	{
		get => _busy;
		set
		{
			if (_busy != value)
			{
				(_busy, _turn, _since) = (value, 0.0, 0.0);
				if (value && Motion.Enabled)
				{
					Frames.Run(Turn);
				}
				InvalidateVisual();
			}
		}
	}

	private bool Turn(double dt)
	{
		_since += dt;
		_turn = (_turn + dt * 360.0) % 360.0;
		if (_since > 0.15)
		{
			InvalidateVisual();
		}
		return _busy && _since < 8.0 && IsVisible;
	}

	protected override Size MeasureOverride(Size available) => new Size(double.IsNaN(Width) ? Want : Width, double.IsNaN(Height) ? High : Height);

	protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnPropertyChanged(e);
		if (e.Property == IsMouseOverProperty || e.Property == IsPressedProperty || e.Property == IsKeyboardFocusedProperty || e.Property == IsEnabledProperty)
		{
			InvalidateVisual();
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));   // (all of it can be hit, also where nothing is drawn)
		bool over = IsMouseOver && IsEnabled, down = IsPressed;
		Point mid = new Point(w / 2.0, h / 2.0);
		double round;
		Rect at;
		switch (_form)
		{
		case NoticesForm.Sign:
		{
			double d = Math.Min(24.0, Math.Min(w, h));
			at = new Rect(mid.X - d / 2.0, mid.Y - d / 2.0, d, d);
			round = _l.Kind switch { StyleKind.Mac => d / 2.0, StyleKind.Windows81 => 0.0, StyleKind.Windows7 => 3.0, _ => 4.0 };
			if (over || down)
			{
				dc.DrawRoundedRectangle(down ? _l.PlateDown : _l.PlateOver, null, at, round, round);
			}
			NoticesSigns.Draw(dc, Sign, mid, over || down ? _l.High ? _l.MainInk : _l.Ink : _l.Ink2);
			break;
		}
		case NoticesForm.Close:
		{
			if (_l.Mac)
			{
				double wide = _word.Length == 0 ? 20.0 : w, tall = Math.Min(20.0, h);
				at = new Rect(mid.X - wide / 2.0, mid.Y - tall / 2.0, wide, tall);
				round = tall / 2.0;
				dc.DrawRoundedRectangle(_l.High ? _l.Body : _l.Dark ? over ? CloseDarkOver : CloseDark : over ? CloseLightOver : CloseLight, null, at, round, round);
				Look.GlassEdge(dc, at, round, _l.Dark);
				if (_word.Length == 0)
				{
					NoticesSigns.Draw(dc, NoticesSign.Close, mid, _l.Ink, 0.86);
				}
				else
				{
					OneLine l = Line(0.0);
					l.Draw(dc, Math.Round((w - l.Width) / 2.0), mid.Y - l.Height / 2.0);
				}
			}
			else
			{
				double d = _l.Aero ? 18.0 : 24.0;
				at = new Rect(mid.X - d / 2.0, mid.Y - d / 2.0, d, d);
				round = _l.Aero ? 2.5 : _l.Metro ? 0.0 : 4.0;
				if (_l.Aero && !_l.High && (over || down))
				{
					dc.DrawRoundedRectangle(down ? AeroRedDown : AeroRed, AeroRedEdge, new Rect(at.X + 0.5, at.Y + 0.5, d - 1.0, d - 1.0), round, round);
				}
				else if (over || down)
				{
					dc.DrawRoundedRectangle(down ? _l.PlateDown : _l.PlateOver, null, at, round, round);
				}
				NoticesSigns.Draw(dc, NoticesSign.Close, mid, _l.Aero && !_l.High && (over || down) ? Brushes.White : over || down ? _l.High ? _l.MainInk : _l.Ink : _l.Ink2, _l.Aero ? 0.86 : 1.0);
			}
			break;
		}
		case NoticesForm.Send:
		{
			double d = Math.Min(w, h);
			at = new Rect(mid.X - d / 2.0, mid.Y - d / 2.0, d, d);
			round = _l.Kind switch { StyleKind.Mac => d / 2.0, StyleKind.Windows81 => 0.0, StyleKind.Windows7 => 3.0, _ => 4.0 };
			bool can = IsEnabled;
			dc.DrawRoundedRectangle(can ? _l.Main : _l.Tiled ? SendOff : _l.Plate, null, at, round, round);
			if (over || down)
			{
				dc.DrawRoundedRectangle(down ? Shade2 : Shade1, null, at, round, round);
			}
			if (_busy && _since > 0.15)
			{
				Ring(dc, mid, 5.5, _l.MainInk);
			}
			else
			{
				NoticesSigns.Draw(dc, NoticesSign.Send, mid, can ? _l.MainInk : _l.Tiled ? SendOffInk : _l.Ink2, 1.05);
			}
			break;
		}
		default:
		{
			at = new Rect(0.0, 0.0, w, h);
			round = _l.Kind switch { StyleKind.Mac => h / 2.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 3.0, _ => 0.0 };
			if (_form != NoticesForm.Link)
			{
				Plate(dc, at, round, over, down);
			}
			bool red = _form != NoticesForm.Link && Red(over, down);
			Brush word = _form == NoticesForm.Link ? _l.Danger : Main ? MainInk : red ? Brushes.White : _l.Ink;
			bool sign = Sign != NoticesSign.None, high = _l.High && (over || down) && !Main;
			double room = Math.Max(8.0, LeftWords ? w - 36.0 : w - 2.0 * (_form == NoticesForm.Key ? Side - Tight : Side) - (sign ? 14.0 : 0.0));
			OneLine l = Line(room);
			double all = l.Width + (sign ? 14.0 : 0.0), x = LeftWords ? _l.Mac ? 12.0 : 10.0 : Math.Round((w - all) / 2.0);
			if (_busy && _since > 0.15)
			{
				Ring(dc, mid, 6.0, word);
				break;
			}
			if (high || red)
			{
				new OneLine(_word, _l.Face, Size, red ? Brushes.White : _l.MainInk, 1.0, room).Draw(dc, x, Math.Round((h - l.Height) / 2.0));
			}
			else
			{
				l.Draw(dc, x, Math.Round((h - l.Height) / 2.0) - (_form == NoticesForm.Link ? 0.0 : 0.0));
			}
			if (sign)
			{
				NoticesSigns.Draw(dc, Sign, new Point(LeftWords ? w - 14.0 : x + l.Width + 9.0, h / 2.0 + 0.5), high ? _l.MainInk : LeftWords ? _l.Ink2 : word, LeftWords ? 1.0 : 0.86);
			}
			if (_form == NoticesForm.Link && over)
			{
				dc.DrawRectangle(_l.Danger, null, new Rect(x, h - 2.5, l.Width, 1.0));
			}
			break;
		}
		}
		if (IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice || QaFocus)
		{
			Pen ring = new Pen(_l.High ? SystemColors.HighlightBrush : Main && _form == NoticesForm.Key ? MainInk : _l.Ink, 1.5);
			double inset = _form == NoticesForm.Link ? -1.0 : 2.5;
			dc.DrawRoundedRectangle(null, ring, new Rect(at.X + inset, at.Y + inset, Math.Max(0.0, at.Width - 2.0 * inset), Math.Max(0.0, at.Height - 2.0 * inset)), Math.Max(0.0, round - inset), Math.Max(0.0, round - inset));
		}
	}

	internal bool QaFocus;

	// The one that refuses or stops turns red under the pointer, with a white word.
	private bool Red(bool over, bool down) => Danger && !Main && !_l.High && !_l.Tiled && (over || down);

	// What the words of the buttons and of an empty field stand on, at rest and under the pointer, from below to above.
	internal static IEnumerable<(string What, Brush Word, Brush[] On)> QaPlates(NoticesLook l)
	{
		Brush plain = l.Aero ? l.Dark ? AeroDark : AeroLight : l.Plate, over = l.Aero ? l.Dark ? AeroOverDark : AeroOver : l.PlateOver;
		Brush[] strip = l.Tiled ? new[] { TileShade } : Array.Empty<Brush>();
		yield return ("button", l.Ink, strip.Append(plain).ToArray());
		yield return ("button under the pointer", l.Ink, strip.Append(over).ToArray());
		yield return ("red button", l.Danger, strip.Append(l.Aero ? plain : l.DangerPlate).ToArray());
		yield return ("red button under the pointer", Brushes.White, l.Tiled ? strip.Append(over).ToArray() : new[] { RedFill });
		yield return ("meant button", l.Tiled ? SendDark : l.MainInk, new[] { l.Tiled ? Brushes.White : l.Main });
		yield return ("red line", l.Danger, Array.Empty<Brush>());
		yield return ("empty field", l.Tiled ? NoticesLook.Solid(NoticesLook.Hex(0x5F5750)) : l.Ink2, new[] { l.Field });
	}

	private void Plate(DrawingContext dc, Rect at, double r, bool over, bool down)
	{
		if (_l.High)
		{
			dc.DrawRoundedRectangle(Main || over || down ? SystemColors.HighlightBrush : _l.Plate, new Pen(SystemColors.WindowTextBrush, 1.0), new Rect(0.5, 0.5, at.Width - 1.0, at.Height - 1.0), r, r);
			return;
		}
		if (_l.Aero)
		{
			Brush body = Main ? _l.Main : Red(over, down) ? RedFill : down ? _l.Dark ? AeroDownDark : AeroDown : over ? _l.Dark ? AeroOverDark : AeroOver : _l.Dark ? AeroDark : AeroLight;
			dc.DrawRoundedRectangle(body, _l.Dark ? AeroEdgeDark : AeroEdge, new Rect(0.5, 0.5, at.Width - 1.0, at.Height - 1.0), r, r);
			dc.DrawRoundedRectangle(null, _l.Dark ? AeroShineDark : AeroShine, new Rect(1.5, 1.5, at.Width - 3.0, at.Height - 3.0), r - 1.0, r - 1.0);
			if (Main && (over || down) || Red(false, down))
			{
				dc.DrawRoundedRectangle(down ? Shade2 : Shade1, null, at, r, r);
			}
			return;
		}
		if (_l.Tiled && !Main && (_form == NoticesForm.Small || LeftWords))
		{
			dc.DrawRectangle(TileShade, null, at);   // (alone on a tile: the strip under the other buttons is not there)
		}
		dc.DrawRoundedRectangle(Main ? _l.Tiled ? Brushes.White : _l.Main : Red(over, down) ? RedFill : down ? _l.PlateDown : over ? _l.PlateOver : Danger ? _l.DangerPlate : _l.Plate, null, at, r, r);
		if (Main && (over || down) || Red(false, down))
		{
			dc.DrawRoundedRectangle(down ? Shade2 : Shade1, null, at, r, r);
		}
		if (_l.Eleven && !Main)
		{
			dc.DrawRoundedRectangle(null, _l.Dark ? ElevenDark : ElevenLight, new Rect(0.5, 0.5, at.Width - 1.0, at.Height - 1.0), r - 0.5, r - 0.5);
		}
	}

	private void Ring(DrawingContext dc, Point mid, double r, Brush ink)
	{
		double a = _turn * Math.PI / 180.0, b = a + Math.PI * 1.5;
		StreamGeometry g = new StreamGeometry();
		using (StreamGeometryContext c = g.Open())
		{
			c.BeginFigure(new Point(mid.X + r * Math.Cos(a), mid.Y + r * Math.Sin(a)), false, false);
			c.ArcTo(new Point(mid.X + r * Math.Cos(b), mid.Y + r * Math.Sin(b)), new Size(r, r), 0.0, true, SweepDirection.Clockwise, true, false);
		}
		g.Freeze();
		dc.DrawGeometry(null, new Pen(ink, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
	}

	private static Brush S(int rgb, byte a = 0xFF) => NoticesLook.Solid(Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

	private static Brush F(int a, int b) => NoticesLook.Fall(NoticesLook.Hex(a), NoticesLook.Hex(b));

	private static Pen P(int rgb, byte a = 0xFF)
	{
		Pen p = new Pen(S(rgb, a), 1.0);
		p.Freeze();
		return p;
	}

	private static readonly Brush CloseDark = S(0x4B4742), CloseDarkOver = S(0x625D57), CloseLight = S(0xF4F1EE), CloseLightOver = S(0xFFFFFF), Shade1 = S(0, 0x18), Shade2 = S(0, 0x34), SendOff = S(0xE6E2DE), SendDark = S(0x1F1A16), TileShade = S(0, 0x29), RedFill = S(0xB3261E), SendOffInk = S(0x6F6760),
		AeroLight = F(0xF6F6F6, 0xDCDCDC), AeroDark = F(0x46433F, 0x322F2C), AeroOver = F(0xEAF1FB, 0xC4D8F0), AeroOverDark = F(0x4C5B70, 0x36445A), AeroDown = F(0xC9DAEF, 0xA9C3E4), AeroDownDark = F(0x2F3B4B, 0x3D4B60),
		AeroRed = F(0xE0907F, 0xB23A22), AeroRedDown = F(0xB4604E, 0x8A2A16);

	private static readonly Pen AeroEdge = P(0x7D7D7D), AeroEdgeDark = P(0x141210), AeroShine = P(0xFFFFFF, 0xB0), AeroShineDark = P(0xFFFFFF, 0x20), AeroRedEdge = P(0x5E1C10), ElevenDark = P(0xFFFAF4, 0x12), ElevenLight = P(0, 0x16);
}

// What somebody has written or chosen and not sent yet, by notice and field: a card can go in many ways (by hand, for the list, for another
// colour), and the words must not go with it. In memory only, and gone as soon as they are sent or the notice is cleared.
internal static class NoticesDrafts
{
	private const int AtMost = 32;

	private static readonly List<(string Notice, string Field, string Words)> All = new List<(string, string, string)>();

	internal static int Count => All.Count;

	// (the next message of a chat is another notice, but the same answer)
	internal static string Key(Notice n) => n.Chat.Length > 0 ? n.Program + "|" + n.Chat : n.Id;

	internal static string? Of(Notice n, string field)
	{
		string key = Key(n);
		int at = All.FindIndex(d => d.Notice == key && d.Field == field);
		return at < 0 ? null : All[at].Words;
	}

	// plain: what stands there by itself.
	internal static void Keep(Notice n, string field, string words, string plain)
	{
		string key = Key(n);
		All.RemoveAll(d => d.Notice == key && d.Field == field);
		if (words != plain && words.Trim().Length > 0)
		{
			All.Add((key, field, words));
			if (All.Count > AtMost)
			{
				All.RemoveAt(0);
			}
		}
	}

	internal static void Drop(Notice n)
	{
		string key = Key(n);
		All.RemoveAll(d => d.Notice == key);
	}
}

// Where an answer is written. Enter sends it, Shift+Enter begins a new line, Escape leaves the field and keeps the words.
internal sealed class NoticesField : Grid
{
	private readonly NoticesLook _l;

	internal readonly NoticeInput Input;

	internal readonly TextBox Box;

	internal readonly NoticesKey? Send;

	private readonly TextBlock _hint;

	internal Action? Grew, Wanted, Left, Written, Act;

	// words: what was written in it before. sends: with the sign for it in the field.
	internal NoticesField(NoticesLook l, NoticeInput input, string sendName, string? words, bool sends)
	{
		(_l, Input) = (l, input);
		string name = NoticesWords.Clean(input.Title.Length > 0 ? input.Title : input.Hint.Length > 0 ? input.Hint : "Answer");
		Brush ink = l.Tiled ? NoticesLook.Solid(NoticesLook.Hex(0x1F1A16)) : l.Ink, soft = l.Tiled ? NoticesLook.Solid(NoticesLook.Hex(0x5F5750)) : l.Ink2;
		double size = l.Eleven ? 14.0 : l.Aero ? 12.0 : 13.0, left = l.Mac ? 13.0 : 10.0, right = !sends ? left : l.Mac ? 34.0 : 38.0;
		Box = new TextBox { Text = words ?? input.Value, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = 2000, Background = Brushes.Transparent, BorderThickness = default, Foreground = ink, CaretBrush = ink, SelectionBrush = l.Main, MinHeight = 0.0, Padding = default, Margin = new Thickness(left, 0.0, right, 0.0), VerticalAlignment = VerticalAlignment.Center, FontFamily = l.Face.FontFamily, FontSize = size, Template = PcSettingsWindow.PlainTextBoxTemplate(), FocusVisualStyle = null, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
		AutomationProperties.SetName(Box, name);
		Box.ToolTip = !sends ? name : "Enter sends it, Shift+Enter starts a new line";
		_hint = new TextBlock { Text = NoticesWords.Clean(input.Hint.Length > 0 ? input.Hint : input.Title), Foreground = soft, FontFamily = l.Face.FontFamily, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false, Margin = new Thickness(left + 2.0, 0.0, right, 0.0), VerticalAlignment = VerticalAlignment.Center };
		Children.Add(_hint);
		Children.Add(Box);
		if (sends)
		{
			Send = new NoticesKey(l, NoticesForm.Send, "", NoticesSign.Send, sendName, () => Act?.Invoke(), "Enter") { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, IsEnabled = Words.Trim().Length > 0 };
			double edge = (32.0 - Send.High) / 2.0;
			Send.Margin = new Thickness(0.0, 0.0, edge, edge);
			Children.Add(Send);
		}
		Cursor = Cursors.IBeam;
		ShowHint();
		Box.TextChanged += delegate
		{
			ShowHint();
			if (Send != null)
			{
				Send.IsEnabled = Words.Trim().Length > 0;
			}
			Written?.Invoke();
			Recount();
		};
		SizeChanged += delegate { Recount(); };   // (words that were there before it had its width)
		Box.IsKeyboardFocusedChanged += delegate { InvalidateVisual(); };
		Box.PreviewMouseLeftButtonDown += delegate { Wanted?.Invoke(); };
		Box.PreviewKeyDown += (_, e) =>
		{
			if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
			{
				e.Handled = true;
				if (Words.Trim().Length > 0)
				{
					Act?.Invoke();
				}
			}
			else if (e.Key == Key.Escape)
			{
				e.Handled = true;
				Left?.Invoke();
			}
		};
	}

	internal string Words => Box.Text;

	private void Recount()
	{
		int lines = ActualWidth > 0.0 ? Lines : _lines;
		if (lines != _lines)
		{
			_lines = lines;
			Grew?.Invoke();
		}
	}

	private int _lines = 1;

	// (the box itself only knows its lines once it has been drawn)
	private int Lines => Math.Clamp(Box.Text.Split('\n').Sum(t => Math.Max(1, OneLine.Wrap(t.TrimEnd('\r'), _l.Face, Box.FontSize, Brushes.Black, 1.0, Math.Max(40.0, ActualWidth - Box.Margin.Left - Box.Margin.Right - 6.0), 4).Length)), 1, 3);

	internal double High => 32.0 + (_lines - 1) * Math.Round(Box.FontSize * 1.36);

	private void ShowHint() => _hint.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		e.Handled = true;
		Wanted?.Invoke();
		Box.Focus();
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, r = _l.Kind switch { StyleKind.Mac => 16.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 2.0, _ => 0.0 };
		bool own = Box.IsKeyboardFocused;
		double edge = _l.Tiled || _l.High ? 2.0 : 1.0;
		Brush line = own && !_l.Eleven ? _l.High ? SystemColors.HighlightBrush : _l.Tiled ? _l.Main : _l.Ink2 : _l.Tiled ? TiledEdge : _l.FieldEdge;
		dc.DrawRoundedRectangle(_l.Field, new Pen(line, edge), new Rect(edge / 2.0, edge / 2.0, w - edge, h - edge), Math.Max(0.0, r - edge / 2.0), Math.Max(0.0, r - edge / 2.0));
		if (_l.Eleven && !_l.High)
		{
			// (the line under it: in the accent while it is written in)
			dc.PushClip(new RectangleGeometry(new Rect(0.0, h - (own ? 2.0 : 1.0), w, 2.0)));
			dc.DrawRoundedRectangle(own ? _l.Fill : _l.Ink2, null, new Rect(0.0, 0.0, w, h), r, r);
			dc.Pop();
		}
	}

	private static readonly Brush TiledEdge = NoticesLook.Solid(Color.FromArgb(0x50, 0, 0, 0));
}
