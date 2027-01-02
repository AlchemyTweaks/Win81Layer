#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// The hard cases of cards and list, each of them one that once went wrong: a card that comes while the last one goes, words that were begun, a
// pointer that only lies there, a keyboard that is not given, a screen of another scale.
internal static partial class NoticesDiagnostics
{
	// A question with an answer field: own id, own program, no chat.
	private static Notice Ask(string title, string program = "") => S(NoticesSample.Answer) with { Id = "test:ask" + ++_number, Program = program.Length > 0 ? program : "ask.program" + _number, Chat = "", Title = title, MadeUp = false, Long = true };

	private static Notice Stays(string title) => One(title) with { Long = true };

	private static void NoMovement()
	{
		MotionMode before = Motion.Mode;
		foreach (MotionMode m in new[] { MotionMode.Authentic, MotionMode.Reduced, MotionMode.Off })
		{
			Motion.Mode = m;
			try
			{
				Live((s, e) =>
				{
					for (int i = 0; i < 8; i++)
					{
						s.Show(Stays("n" + i) with { Program = "storm." + i });
					}
					T.Rest(150);
					T.Check($"movement {m}: eight at once are one card that counts them, and it stays there", s.QaColumn?.QaCards is [{ N: { Kind: NoticeKind.Summary, Summary.Count: 8 } }], s.QaColumn == null ? "no window" : s.QaColumn.QaCards.Length + " cards");
				});
				Live((s, e) =>
				{
					s.Show(One("first"));
					T.Rest(60);
					s.QaColumn!.QaTimeIsOver();
					Notice b = Stays("second");
					NoticeTaken t = s.Show(b);
					T.Rest(200);
					T.Check($"... one that comes in the moment the last one goes is there", t == NoticeTaken.Card && s.QaColumn?.QaCards.Any(c => c.N.Id == b.Id) == true && T.Until(() => e.Asked.Contains("drawn " + b.Id)), t + (s.QaColumn == null ? ", no window" : ""));
				});
			}
			finally
			{
				Motion.Mode = before;
			}
		}
	}

	private static void WhoHasTheKeyboard()
	{
		Live(static (s, e) =>
		{
			e.Answer = NoticeDone.Sent;
			s.Show(Ask("other"));
			s.Show(Ask("one"));
			NoticesColumn c = s.QaColumn!;
			NoticesCard card = c.QaCards[0];
			card.Unfold(true);
			c.Write(card);
			card.QaFields[0].Box.Text = "yes";
			bool had = c.HasKeyboard && !c.QaTicks;
			Press(card.QaFields[0].Send!);
			T.Check("answered in one of two: the keyboard goes back at once", had && !c.HasKeyboard && c.QaCards.Length == 1, $"{had} {c.HasKeyboard} {c.QaCards.Length}");
			T.Rest(600);
			double left = c.QaLeft(0);
			T.Rest(60);
			T.Check("... and the time of the other one goes on", c.QaTicks && c.QaLeft(0) < left);
			card = c.QaCards[0];
			c.Write(card);
			card.QaFields[0].Left!();
			T.Check("... also when its field is left empty", !c.HasKeyboard && c.QaCards.Length == 1);
			c.Write(card);
			card.QaFields[0].Box.Text = "half";
			card.QaFields[0].Left!();
			T.Check("... but not when something stands in it", c.HasKeyboard);
			card.QaFields[0].Box.Text = "";
			card.QaFields[0].Left!();

			s.Show(Ask("third"));
			s.NextCard();
			NoticesCard first = c.QaCards[0], second = c.QaCards[1];
			c.Write(first);
			first.QaFields[0].Box.Text = "yes";
			Press(first.QaFields[0].Send!);
			T.Check("when the key for the cards was pressed it goes on to the next card", c.HasKeyboard && c.QaAt == second, c.HasKeyboard + "");
		});
		Live(static (s, e) =>
		{
			e.Answer = NoticeDone.Sent;
			for (int i = 0; i < 3; i++)
			{
				s.Show(Ask("pile " + i, "one.program"));
			}
			NoticesColumn c = s.QaColumn!;
			NoticesCard card = c.QaCards[0];
			card.Unfold(true);
			c.Write(card);
			card.QaFields[0].Box.Text = "yes";
			bool pile = c.QaCards.Length == 1 && c.HasKeyboard;
			Press(card.QaFields[0].Send!);
			T.Check("... and when others lie under it", pile && c.QaCards is [{ N.Title: "pile 1" }] && !c.HasKeyboard, $"{pile} {c.QaCards.Length} {c.HasKeyboard}");
		});
		Live(static (s, e) =>
		{
			NoticesColumn.QaRefused = true;
			try
			{
				s.Show(Stays("a"));
				NoticesColumn c = s.QaColumn!;
				T.Rest(80);
				s.NextCard();
				T.Check("Windows does not give us the keyboard: nobody waits for it", !c.HasKeyboard && T.Until(() => c.QaTicks));
				T.Rest(500);
				NoticeTaken t = s.Show(Stays("b"));
				T.Check("... the next one is on a card, and the time goes on", t == NoticeTaken.Card && c.QaCards.Length == 2 && c.QaPill.Length == 0 && c.QaTicks, t + " " + c.QaPill);
				c.Active();
				bool late = !c.HasKeyboard;
				T.Rest(1100);
				c.Active();
				T.Check("... when the window becomes active long after, nobody asked for it any more", !c.HasKeyboard || !late);
				s.NextCard();
				c.Active();
				T.Check("... a moment after, it has the keyboard", c.HasKeyboard && c.QaAt == c.QaCards[0]);
			}
			finally
			{
				NoticesColumn.QaRefused = false;
			}
		});
	}

	// Words that were written and not sent: every way a card can go.
	private static void BegunAnswers()
	{
		static NoticesCard? Row(NoticesSurface s, Notice n) => s.QaList?.QaCards.FirstOrDefault(c => c.N.Id == n.Id);
		static string Words(NoticesCard? c) => c == null ? "no card" : c.QaFields.Count == 0 ? "no field" : c.QaFields[0].Words;
		static void Call(object of, string name) => of.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(of, new object?[] { null, EventArgs.Empty });
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11 })
		{
			Notice a = Ask("a");
			Live((s, e) =>
			{
				s.Show(a);
				NoticesColumn c = s.QaColumn!;
				NoticesCard card = c.QaCards[0];
				card.Unfold(true);
				card.QaFields[0].Box.Text = "half a sentence";
				s.TakeAway(a.Id);
				T.Check($"{kind}: its program takes it back while somebody writes: card and words stay, and it says so", c.QaCards.Length == 1 && Words(card) == "half a sentence" && card.QaFailed.StartsWith("Taken back by ", StringComparison.Ordinal), card.QaFailed);
				e.Answer = NoticeDone.Failed;
				Press(card.QaFields[0].Send!);
				T.Check("... sending it says that it did not arrive", c.QaCards.Length == 1 && Words(card) == "half a sentence" && card.QaFailed.StartsWith("Could not send", StringComparison.Ordinal), card.QaFailed);
				c.PointerOn(true);
				card.QaFields[0].Box.Text = "";
				c.PointerOn(false);
				T.Check("... empty again: then it goes, and the engine is not told what it said itself", c.QaCards.Length == 0 && !e.Asked.Any(static x => x.StartsWith("gone", StringComparison.Ordinal)));
			}, kind);

			Live((s, e) =>
			{
				s.Show(a);
				NoticesColumn c = s.QaColumn!;
				c.QaCards[0].Unfold(true);
				c.QaCards[0].QaFields[0].Box.Text = "for the list";
				c.QaCards[0].Unfold(false);
				s.ToggleList();
				s.QaList!.QaSettle();
				NoticesCard? row = Row(s, a);
				T.Check($"{kind}: the list is opened meanwhile: the words are in it", Words(row) == "for the list" && row!.QaPlaces.Any(static p => p.What is NoticesField), Words(row));
				row!.QaFields[0].Box.Text = "and more\nof it";
				s.ToggleList();
				s.QaList?.QaSettle();
				T.Until(() => !s.ListOpen);
				T.Rest(260);
				s.ToggleList();
				s.QaList!.QaSettle();
				T.Check("... and when it was closed by a click beside it, the next time", Words(Row(s, a)) == "and more\nof it", Words(Row(s, a)));
				T.Rest(50);
				T.Check("... with room for both lines", Row(s, a)!.QaFields[0].High > 45.0, Row(s, a)!.QaFields[0].High + "");
				Call(s.QaList, "Repainted");
				T.Until(() => !s.ListOpen);
				T.Rest(260);
				s.ToggleList();
				s.QaList!.QaSettle();
				T.Check("... and when light became dark", Words(Row(s, a)) == "and more\nof it", Words(Row(s, a)));
				e.Answer = NoticeDone.Sent;
				Press(Row(s, a)!.QaFields[0].Send!);
				T.Check("... sent: then nothing of them is kept", NoticesDrafts.Count == 0, NoticesDrafts.Count + "");
			}, kind, new[] { a });

			Live((s, e) =>
			{
				s.Show(a);
				NoticesColumn c = s.QaColumn!;
				NoticesCard card = c.QaCards[0];
				card.Unfold(true);
				c.Write(card);
				card.QaFields[0].Box.Text = "put away";
				Call(c, "Repaint");
				T.Rest(60);
				T.Check($"{kind}: another colour while the card is there: drawn anew, with its words", c.QaCards.Length == 1 && c.QaCards[0] != card && c.QaCards[0].Open && Words(c.QaCards[0]) == "put away");
				c.QaCards[0].QaFields[0].Left!();
				c.Key_(Key.Escape, ModifierKeys.None, true);
				T.Check("... Esc, and Esc once more: the card goes", c.QaCards.Length == 0);
				s.ToggleList();
				s.QaList!.QaSettle();
				T.Check("... the words are in the list", Words(Row(s, a)) == "put away", Words(Row(s, a)));
				s.QaList.Clear(Row(s, a)!);
				T.Check("... cleared: then nothing of them is kept", NoticesDrafts.Count == 0, NoticesDrafts.Count + "");
			}, kind, new[] { a });
		}
		Live(static (s, e) =>
		{
			Notice first = Ask("first") with { Chat = "a chat" }, next = first with { Id = "test:next", Title = "next" };
			s.Show(first);
			NoticesCard card = s.QaColumn!.QaCards[0];
			card.Unfold(true);
			card.QaFields[0].Box.Text = "half";
			s.TakeAway(first.Id);
			bool said = card.QaFailed.Length > 0;
			s.Show(next);
			T.Check("taken back, and then the next one of that chat: on the same card, with the words, and nothing is said about the old one", said && card.QaFailed.Length == 0 && s.QaColumn!.QaCards.Length == 1 && card.N.Id == next.Id && Words(card) == "half", card.QaFailed);
			card.QaFields[0].Box.Text = "";
		});
		NoticesCard one = new NoticesCard(new NoticesLook(StyleKind.Mac, false), new Nowhere(), Ask("one", "same.program"), 344.0, false);
		Notice first = one.N, next = Ask("two", "same.program");
		one.QaFields[0].Box.Text = "for the first";
		one.Say(next, 0, 1);
		bool empty = one.QaFields[0].Words.Length == 0;
		one.Say(first, 0, 1);
		T.Check("the next one of a pile never gets the answer to the one before", empty && one.QaFields[0].Words == "for the first");
		one.Say(first with { Lines = new[] { "other words" }, Buttons = first.Buttons.ToArray(), Inputs = first.Inputs.ToArray() }, 0, 1);
		T.Check("... and late news of the same one take nothing away", one.QaFields[0].Words == "for the first");
		NoticesDrafts.Drop(first);
		for (int i = 0; i < 100; i++)
		{
			NoticesDrafts.Keep(Ask("n" + i), "a", "words", "");
		}
		T.Check("... and not more of them than a hand can write are kept", NoticesDrafts.Count == 32, NoticesDrafts.Count + "");
		typeof(NoticesDrafts).GetField("All", BindingFlags.Static | BindingFlags.NonPublic)!.FieldType.GetMethod("Clear")!.Invoke(typeof(NoticesDrafts).GetField("All", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null), null);
	}

	private static bool Down(UIElement at)
	{
		MouseButtonEventArgs m = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
		at.RaiseEvent(m);
		return !m.Handled;
	}

	private static void Enters(UIElement card) => card.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseEnterEvent });

	private static void ThePointer() => Live(static (s, e) =>
	{
		try
		{
			NoticesSpot at = NoticesSurface.QaSpot!(new NoticesLook(StyleKind.Mac, false));
			(int X, int Y) p = (at.Px.X + (int)(at.Left + at.Wide - 30.0), at.Px.Y + (int)at.End + 20);
			NoticesColumn.QaPointer = p;
			Notice secret = S(NoticesSample.Chat) with { Id = "test:hidden", Chat = "", Hide = true, Long = true };
			s.Show(secret);
			NoticesColumn c = s.QaColumn!;
			NoticesCard card = c.QaCards[0];
			card.Look_(true);
			bool shut = !Down(card.QaClose) && !Down(card);
			card.Look_(false);
			T.Check("a card that slides under a pointer that lies still: nobody meant to click it, nor its x", shut && !c.Press(card));
			T.Rest(200);
			T.Check("... as long as it moves, and a moment after", !c.Press(card) || c.QaX(0) == 0.0);
			Enters(card);
			T.Check("... and nobody points at it: the time goes on, hidden words stay hidden", !c.Points && c.QaTicks && !card.Over);
			T.Check("... after that a click is a click", T.Until(() => c.Press(card), 3000) && Down(card.QaClose));
			NoticeTaken t = s.Show(Stays("second"));
			T.Check("... a new one comes at once, and the first ones move", t == NoticeTaken.Card && c.QaCards.Length == 2 && c.QaPill.Length == 0 && !c.Press(c.QaCards[0]), c.QaPill);
			c.QaSettle();
			NoticesColumn.QaPointer = (p.X + 2, p.Y);
			bool still = !c.Points;
			NoticesColumn.QaPointer = (p.X + 5, p.Y);
			Enters(c.QaCards[0]);
			T.Check("three points further somebody points: the time stands still, its signs come", still && c.Points && !c.QaTicks && c.QaCards[0].Over);
			s.Show(Stays("third"));
			T.Check("... and a new one waits", c.QaCards.Length == 2 && c.QaPill == "1 new", c.QaPill);
		}
		finally
		{
			NoticesColumn.QaPointer = null;
		}
	});

	private static void TheDrag() => Live(static (s, e) =>
	{
		s.Show(Stays("first"));
		NoticesColumn c = s.QaColumn!;
		NoticesCard card = c.QaCards[0];
		bool on = T.Until(() => c.QaX(0) < 220.0, 3000);
		double was = c.QaX(0);
		card.PressDown();
		T.Rest(60);
		T.Check("a card that is caught on its way stands still", on && was > 1.0 && c.QaX(0) == was, $"{was:0.0} {c.QaX(0):0.0}");
		card.Pull(5.0, 6.0);
		bool not = c.QaX(0) == was;
		card.Pull(7.0, 6.0);
		double one = c.QaX(0) - was;
		card.Pull(17.0, 6.0);
		double eleven = c.QaX(0) - was;
		card.Pull(-3.0, 6.0);
		T.Check("... and goes with the hand from there, without a jump", not && Math.Abs(one - 1.0) < 0.01 && Math.Abs(eleven - 11.0) < 0.01 && Math.Abs(c.QaX(0) - Math.Max(0.0, was - 9.0)) < 9.0, $"{one:0.00} {eleven:0.00} {c.QaX(0) - was:0.00}");
		c.Grab(card, false);
		c.QaSettle();
		T.Check("... let go it comes to its place", c.QaX(0) == 0.0 && c.QaCards.Length == 1);
		c.Grab(card, true);
		c.Drag(card, 1.0, 0.0, end: false);
		T.Check("... one that lies still begins with one point", Math.Abs(c.QaX(0) - 1.0) < 0.01);
		c.Drag(card, 1.0, 0.0, end: true);
		c.Grab(card, false);
	});

	// From the card outward the shadow only gets lighter: no bright line along the foot, no stripes at another scale.
	private static void TheShadow()
	{
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows7 })
		{
			foreach (bool dark in new[] { true, false })
			{
				string bad = "";
				double most = 0.0;
				Under(kind, dark, null, delegate
				{
					NoticesLook l = new NoticesLook(kind, false);
					foreach (double scale in new[] { 1.0, 1.25, 1.5, 2.25 })
					{
						int side = (int)(140.0 * scale);
						DrawingVisual v = new DrawingVisual();
						using (DrawingContext dc = v.RenderOpen())
						{
							dc.DrawRectangle(Brushes.White, null, new Rect(0.0, 0.0, 140.0, 140.0));
							l.Back(dc, new Rect(30.0, 30.0, 80.0, 80.0), null, null, 0, false);
						}
						RenderTargetBitmap b = new RenderTargetBitmap(side, side, 96.0 * scale, 96.0 * scale, PixelFormats.Pbgra32);
						b.Render(v);
						byte[] p = new byte[side * side * 4];
						b.CopyPixels(p, side * 4, 0);
						int mid = (int)(70.0 * scale), from = (int)Math.Ceiling(110.0 * scale), to = (int)Math.Floor(30.0 * scale) - 1;
						int Light(int x, int y) => p[(y * side + x) * 4 + 1];
						foreach ((string where, Func<int, int> at) in new (string, Func<int, int>)[] { ("foot", i => Light(mid, from + i)), ("right", i => Light(from + i, mid)), ("left", i => Light(to - i, mid)), ("top", i => Light(mid, to - i)) })
						{
							for (int i = 1; i < (int)(13.0 * scale); i++)
							{
								if (at(i) < at(i - 1) - 1)   // (one step of 255 is how two half covered points add up, and nobody sees it)
								{
									bad += $" {where} {scale} at {i}: {at(i - 1)} {at(i)}";
									break;
								}
							}
							if (at((int)(13.0 * scale)) != 255)
							{
								bad += $" {where} {scale} too far";
							}
						}
						int edge = (int)Math.Floor(110.0 * scale);
						if (edge < from && Light(mid, edge) > Math.Max(Light(mid, edge - (int)(6.0 * scale)), Light(mid, from)) + 1)
						{
							bad += $" line {scale}: {Light(mid, edge - (int)(6.0 * scale))} {Light(mid, edge)} {Light(mid, from)}";   // (the row in which the card ends half way)
						}
						most = Math.Max(most, 255.0 - Light(mid, from));
					}
				});
				T.Check($"shadow of {kind} {(dark ? "dark" : "light")}: outward it only gets lighter, at every scale", bad.Length == 0 && most > 8.0, bad + $" ({most:0})");
			}
		}
	}

	private static void HeardOnce() => Live(static (s, e) =>
	{
		s.Show(Stays("first"));
		T.Check("the first card is said when its window is there, and once", T.Until(() => NoticesSay.Qa.Count > 0) && NoticesSay.Qa is [string said] && said.Contains("first", StringComparison.Ordinal), string.Join(" | ", NoticesSay.Qa));
		s.Show(Stays("second"));
		T.Check("... the next one at once", NoticesSay.Qa.Count == 2);
	});

	[DllImport("user32.dll")]
	private static extern nint SendMessageW(nint w, uint what, nint a, ref Place4 rect);

	[StructLayout(LayoutKind.Sequential)]
	private struct Place4
	{
		public int Left, Top, Right, Bottom;
	}

	private static void OtherScale()
	{
		Notice[] kept = Enumerable.Range(0, 4).Select(static i => One("kept " + i)).ToArray();
		Live((s, e) =>
		{
			static (double Dpi, (int, int) Size) To15(Window w)
			{
				nint h = new WindowInteropHelper(w).Handle;
				(int wide, int high) = NoticesPlaceOf.Size(h);
				Place4 larger = new Place4 { Left = -6000, Top = -6000, Right = -6000 + wide * 3 / 2, Bottom = -6000 + high * 3 / 2 };
				SendMessageW(h, 0x02E0, 144 << 16 | 144, ref larger);
				T.Rest(80);
				return (VisualTreeHelper.GetDpi(w).DpiScaleX, NoticesPlaceOf.Size(h));
			}
			s.Show(Stays("first"));
			NoticesColumn c = s.QaColumn!;
			T.Rest(80);
			(double dpi, (int, int) size) = To15(c);
			T.Check("the cards on a screen of another scale: the window stays as large as it was meant to be", dpi == 1.5 && size == (c.QaSpot.Px.Width, c.QaSpot.Px.Height), $"{dpi} {size} {c.QaSpot.Px.Size}");
			s.ToggleList();
			NoticesList l = s.QaList!;
			T.Rest(80);
			NoticesSpot at = NoticesSurface.QaListSpot!(new NoticesLook(StyleKind.Mac, false, list: true));
			(dpi, size) = To15(l);
			T.Check("... and the list", dpi == 1.5 && size == (at.Px.Width, at.Px.Height), $"{dpi} {size} {at.Px.Size}");
		}, StyleKind.Mac, kept);
	}

	private static void WhatLiesBehind()
	{
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11 })
		{
			Live(static (s, e) =>
			{
				s.Show(Stays("first"));
				NoticesColumn c = s.QaColumn!;
				ImageSource? first = c.QaCards[0].QaGlass;
				T.Rest(100);
				c.QaGlassOld();
				s.Show(Stays("second"));
				ImageSource?[] now = c.QaCards.Select(static x => x.QaGlass).ToArray();
				T.Check("what lies behind is looked at again when a card comes later, and all cards show the same", first != null && now.Length == 2 && now[0] != null && now[0] != first && now[0] == now[1]);
				s.Show(Stays("third"));
				T.Check("... but not for each of many", c.QaCards.Length == 3 && c.QaCards[0].QaGlass == now[0] || GetForegroundWindow() == 0);
			}, kind);
		}
	}

	private static void CallWhileHeld()
	{
		Live(static (s, e) =>
		{
			s.Show(Stays("first"));
			s.Show(Stays("second"));
			s.Show(Stays("third"));
			NoticesColumn c = s.QaColumn!;
			c.QaSettle();
			c.PointerOn(true);
			foreach (NoticesCard x in c.QaCards)
			{
				x.Look_(true);
			}
			s.Show(S(NoticesSample.Call));
			int at = Array.FindIndex(c.QaCards, static x => x.N.Rings);
			T.Check("a small screen that is full: a call is still seen whole", at >= 0 && c.QaPlacesY[at] >= 0.0 && c.QaPlacesY[at] + c.QaCards[at].High <= c.QaSpot.Tall, at < 0 ? "none" : $"{c.QaPlacesY[at]:0} + {c.QaCards[at].High:0} of {c.QaSpot.Tall:0}");
		}, scale: 3.5);
		Live(CallAtTheEnd);
	}

	private static void CallAtTheEnd(NoticesSurface s, NoticesSample.Engine e)
	{
		s.Show(Stays("first"));
		s.Show(Stays("second"));
		NoticesColumn c = s.QaColumn!;
		c.QaSettle();
		c.PointerOn(true);
		s.Show(Stays("late"));
		double[] before = c.QaPlacesY;
		NoticesKey? pill = c.QaPillKey;
		NoticesSounds.QaForget();
		NoticeTaken t = s.Show(S(NoticesSample.Call));
		T.Check("somebody calls while the hand is on a card: it comes at once, at the far end, and rings", t == NoticeTaken.Card && c.QaCards.Length == 3 && c.QaCards[2].N.Rings && NoticesSounds.Qa.Count == 1 && NoticesSounds.Qa[0].StartsWith("ring", StringComparison.Ordinal), t + " " + c.QaCards.Length);
		T.Check("... nothing moves for it, and the small word stays", c.QaPlacesY.Take(2).SequenceEqual(before) && c.QaPlacesY[2] > before[1] && c.QaPill == "1 new" && c.QaPillKey == pill, c.QaPill);
		c.QaSettle();
		T.Check("... after it", Math.Abs(c.QaPillAt.Y - (c.QaPlacesY[2] + c.QaCards[2].High + 8.0)) < 0.01);
		Notice later = Stays("later");
		s.Show(later);
		T.Check("... its words change where they stand", c.QaPill == "2 new" && c.QaPillKey == pill, c.QaPill);
		s.TakeAway(later.Id);
		Press(c.QaCards[2].QaKeys[0]);
		T.Check("... and answered it goes, with the hand still there", c.QaCards.Length == 2 && c.QaPill == "1 new", c.QaCards.Length + " " + c.QaPill);
		c.PointerOn(false);
		T.Check("the hand is away: the one that waited comes", T.Until(() => c.QaCards.Any(static x => x.N.Title == "late")) && c.QaCards.Length == 3 && c.QaPill.Length == 0, string.Join(", ", c.QaCards.Select(static x => x.N.Title)) + " | " + c.QaPill);
		T.Check("... and the small word goes softly", c.QaPillKey == pill && T.Until(() => c.QaPillKey == null), (c.QaPillKey == null) + "");
	}

	private static void ClipboardHeld() => Live(static (s, e) =>
	{
		s.Show(S(NoticesSample.Code) with { Long = true });
		NoticesColumn c = s.QaColumn!;
		NoticesCard card = c.QaCards[0];
		NoticesMenu.QaClipboard = "before";
		NoticesMenu.QaHeld = true;
		try
		{
			card.CopyCode();
			T.Rest(1400);
			T.Check("another program holds the clipboard: the card says so and stays", c.QaCards.Length == 1 && card.QaFailed == "Could not copy. Try again" && NoticesMenu.QaClipboard == "before", card.QaFailed);
			NoticesMenu.QaHeld = false;
			Press(card.QaPlaces.Select(static p => p.What).OfType<NoticesKey>().First(static k => k.Word.StartsWith("Could not copy", StringComparison.Ordinal)));
			T.Check("... pressed again it is copied, and the card goes", NoticesMenu.QaClipboard == "secret 481920" && card.QaFailed.Length == 0 && T.Until(() => c.QaCards.Length == 0, 3000), NoticesMenu.QaClipboard.Length + " " + card.QaFailed);
		}
		finally
		{
			NoticesMenu.QaHeld = false;
		}
	});

	private static void SmallThings()
	{
		NoticesCard Card(StyleKind kind, Notice n, int under = 0, int stands = 1)
		{
			NoticesLook l = new NoticesLook(kind, false);
			NoticesCard c = new NoticesCard(l, new Nowhere(), n, l.Wide, false);
			c.Say(n, under, stands);
			return c;
		}
		Notice plain = One("Short"), long_ = One("A title that needs all the room it can have on a card") with { ProgramName = "Program with a name" };
		Notice away = new Notice { Id = "ours:away", Kind = NoticeKind.Summary, Program = "ours", ProgramName = "Alchemy Launcher", Summary = new NoticeSummary(NoticeHold.Away, 3, Array.Empty<NoticeShare>()), When = DateTimeOffset.Now };
		T.Check("a name stands beside the title whole or not at all, and never our own on what was missed", Card(StyleKind.Mac, plain).QaWho == plain.ProgramName && Card(StyleKind.Mac, long_).QaWho.Length == 0 && Card(StyleKind.Mac, away).QaWho.Length == 0);

		NoticesCard pile = Card(StyleKind.Mac, Stays("pile"), 2, 3);
		pile.Look_(true);
		Rect x = pile.QaPlaces.First(p => p.What == pile.QaClose).At;
		T.Check("the x of a pile with its word ends above the sign, and what can be hit is what is seen", x.Bottom <= 10.0 && x.Height == 18.0 && x.Top >= -10.0, x + "");
		NoticesCard many = Card(StyleKind.Mac, S(NoticesSample.Answer) with { Chat = "" }, 0, 3);
		many.Look_(true);
		Rect o = many.QaPlaces.First(static p => p.What is NoticesKey { Word: "Options" }).At;
		T.Check("Options is as far from foot and side as before, and three points below the number", Math.Abs(many.Front - o.Bottom - 7.0) < 0.01 && Math.Abs(many.Wide - o.Right - 7.0) < 0.01 && o.Top - 26.0 >= 3.0, o + "");

		NoticesCard[] tiles = { Card(StyleKind.Windows81, One("a", "", "b")), Card(StyleKind.Windows81, S(NoticesSample.Greek)), Card(StyleKind.Windows81, One("a") with { Lines = Array.Empty<string>() }) };
		T.Check("on every tile the title begins at the same height, and it is as high as a picture of 90", tiles.All(static t => t.QaTitle == 18.0 && t.High == 90.0), string.Join(" ", tiles.Select(static t => t.QaTitle + "/" + t.High)));

		foreach (StyleKind kind in Kinds)
		{
			Notice chat = S(NoticesSample.LongText) with { Hide = true }, one = S(NoticesSample.LongText) with { Hide = true, Lines = new[] { "One." }, Title = "A" };
			NoticesCard h = Card(kind, chat);
			double shut = h.High;
			h.Look_(true);
			double seen = h.High;
			h.Look_(false);
			T.Check($"{kind}: hidden words are not told by the size of their card", shut == Card(kind, one).High && h.High == shut && seen >= shut, $"{shut} {Card(kind, one).High} {seen}");
		}

		Notice[] kept = Enumerable.Range(0, 40).Select(static i => One("number " + i)).ToArray();
		foreach (StyleKind kind in Kinds)
		{
			Live((s, e) =>
			{
				s.ToggleList();
				NoticesList l = s.QaList!;
				l.QaSettle();
				(double top, double high, double foot) = l.QaView;
				bool clear = top + high <= foot + 0.01;
				l.Key_(Key.PageDown, ModifierKeys.None, true);
				l.QaSettle();
				double page = l.QaScroll;
				NoticesCard? at = l.QaAt;
				l.Key_(Key.PageDown, ModifierKeys.None, true);
				bool on = l.QaScroll > page && l.QaAt != at;
				l.Key_(Key.PageUp, ModifierKeys.None, true);
				l.Key_(Key.PageUp, ModifierKeys.None, true);
				l.Key_(Key.PageUp, ModifierKeys.None, true);
				T.Check($"{kind}: Page Down goes by what fits, Page Up back", page > high * 0.6 && page <= high && on && l.QaScroll == 0.0 && l.QaAt == l.QaCards[0], $"{page:0} of {high:0}, {l.QaScroll:0}");
				l.QaSettle();
				(double gripAt, double grip) = l.QaGrip ?? default;
				bool held = l.BarDown(gripAt + 5.0);
				l.BarTo(gripAt + 25.0);
				double want = 20.0 * (l.QaExtent - high) / (high - grip), got = l.QaScroll;
				l.BarTo(-50.0);
				bool back = l.QaScroll == 0.0, beside = !l.BarDown(high - 3.0) && l.QaScroll > high * 0.6 && l.QaScroll <= high;
				T.Check("... the bar goes with the hand, a click beside it is one page", grip >= 28.0 && held && Math.Abs(got - want) < want * 0.05 + 1.0 && back && beside, $"{got:0.0} of {want:0.0}, {beside}");
				l.Clear(l.QaCards[0]);
				T.Until(() => l.QaCleared == 1);
				l.QaSettle();
				(top, high, foot) = l.QaView;
				T.Check("... and the cards end above the foot", clear && top + high <= foot + 0.01 && l.QaCleared == 1, $"{top + high:0.0} {foot:0.0}");
			}, kind, kept);
			NoticesLook look = new NoticesLook(kind, false, list: true);
			NoticesGroup g = new NoticesGroup(look, 300.0, "A program", null, static () => { }, static () => { });
			g.Say(true, true, 4);
			double[] mids = g.Children.OfType<NoticesKey>().Select(static k => Canvas.GetTop(k) + k.Height / 2.0).ToArray();
			T.Check("... both signs of a group stand on one line", mids.Length == 2 && Math.Abs(mids[0] - mids[1]) <= 0.5, string.Join(" ", mids));
		}
	}
}
