#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Win81Layer;

// From the click on "Ask ..." to the open chat. Nothing is sent from here: an address is opened, or something waits on the clipboard
// until the user puts it into the chat; what was on the clipboard before comes back after that.
internal static class AskSend
{
	// The card that says "Press Ctrl+V" goes after this long by itself.
	internal const double WaitS = 300.0;

	private const string Busy = "Another program holds the clipboard. Try it again in a moment.";

	// The tests: which files there are, and what is told.
	internal static Func<string, bool> Exists = File.Exists;

	internal static Action<string, string>? QaTell;

	internal static void Words(string words)
	{
		if (AskWho.Now is { } who && words.Trim().Length > 0)
		{
			Open(who, words, Array.Empty<string>(), From());
		}
	}

	internal static void Files(IReadOnlyList<string> picked)
	{
		if (AskWho.Now is not { } who)
		{
			return;
		}
		// (only now, on the click: a menu has to open at once. And not on this thread: a drive on the network may not answer for long)
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		Window? from = From();
		Work(delegate
		{
			string[] files = picked.Where(p => AskWho.Fits(p) && Exists(p)).ToArray();
			ui.BeginInvoke((Action)delegate
			{
				if (files.Length > 0)
				{
					Open(who, "", files, from);
				}
				else
				{
					Tell("Nothing can go along", "Only files can go along: no folders, and no file that is gone or can not be reached now.");
				}
			});
		});
	}

	private static void Tell(string title, string text) => (QaTell ?? ((a, b) => AskWindow.Tell(a, b)))(title, text);

	// The window it is asked from. (Quick Search and menus go by themselves: they own nothing.)
	private static Window? From() => Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible && w is NotesWindow or PhotosWindow or FilesWindow);

	private static void Open(AskView.Service who, string words, string[] files, Window? from)
	{
		foreach (AskAssistant old in SmallApp.All<AskAssistant>().ToArray())
		{
			old.Close();
		}
		// It stays above the program it was asked from, and goes with it.
		AskAssistant ask = new AskAssistant(who, words, files);
		if (from is { IsVisible: true })   // (it may have been closed meanwhile)
		{
			ask.Owner = from;
		}
		else
		{
			ask.Topmost = true;
		}
		ask.Present();
	}

	internal static bool InApp(AskView.Service who) => who.App.Length > 0 && SettingsStore.FastSnapshot.AskInApp && AskDesk.Here.HasApp(who);

	// done: null when the chat is on its way, otherwise what went wrong, in words for the user. On the thread that asks.
	// browser: the same without the assistant's own program, for when that does not open. wanted: false once the user has closed the
	// window, asked on any thread.
	internal static void Go(AskPlan plan, Action<string?> done, Func<AskPlan> browser, Func<bool> wanted)
	{
		IAskDesk desk = AskDesk.Here;
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		if (!plan.Waits)
		{
			// (words that were meant for the program do not go into an address of the browser: for that one they wait on the clipboard)
			desk.Open(plan.Link, plan.InApp, () => ui.BeginInvoke((Action)(() => Go(browser(), wrong =>
			{
				if (wrong != null)
				{
					Tell("The chat did not open", wrong);
				}
			}, browser, () => true))));
			done(null);
			return;
		}
		AskKept? before = AskWait.Hand();
		Work(delegate
		{
			AskKept kept = before ?? desk.Keep();
			if (!wanted())
			{
				return;
			}
			// (what could not be read is not replaced either: it would be gone)
			uint there = kept.Busy ? 0 : desk.Put(plan.Words, plan.Files);
			if (there == 0)
			{
				ui.BeginInvoke((Action)(() => done(Busy)));
				return;
			}
			if (!wanted())
			{
				AskWait.Back(desk, kept, there);
				return;
			}
			desk.Open(plan.Link, plan.InApp, () => desk.Open(AskPlan.Web(plan.Link), false));
			ui.BeginInvoke((Action)delegate
			{
				done(null);
				AskWait.Begin(plan, kept, there);
			});
		});
	}

	// The clipboard can keep its reader waiting: never on the thread of the windows.
	internal static void Work(Action act)
	{
		Thread t = new Thread((ThreadStart)delegate
		{
			try
			{
				act();
			}
			catch (Exception ex)
			{
				Logger.Log("Ask: " + ex.Message);
			}
		}) { IsBackground = true, Name = "Ask" };
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
	}
}

// What waits on the clipboard, and what was there before. Windows says when something else is copied; nothing is looked at again
// and again.
internal static class AskWait
{
	private static AskKept? _kept;

	private static uint _there;

	private static bool _putting;

	private static AskCard? _card;

	// The pause before what was there is tried to be brought back again, and how often.
	internal static int AgainMs = 2000;

	private const int AgainMost = 8;

	// A second question before the first one was pasted: what was there at the very beginning goes along. (The first card stays until
	// the second question is in its place: should that not work, nothing is lost.)
	internal static AskKept? Hand() => _kept is { } kept && AskDesk.Here.Now() == _there ? kept : null;

	internal static string Former(AskKept kept) => !kept.Empty ? kept.Part ? "Done brings back what you had copied before, but only as text or a picture." : "Done brings back what you had copied before." : kept.Secret ? "What was copied before was marked as private. It is not kept." : kept.Lost ? "What was copied before could not be kept." : "";

	internal static AskCard Begin(AskPlan plan, AskKept kept, uint there, StyleKind? kind = null, bool? glass = null, bool show = true)
	{
		string what = plan.Files is { } f ? f.Length == 1 ? "The file waits on the clipboard. " : f.Length + " files wait on the clipboard. " : "";
		AskCard card = new AskCard(new AskSign(plan.Who.Id, 18.0), "Press Ctrl+V in the chat", (what + Former(kept)).Trim(), AskSend.WaitS, kind, glass);
		(string, bool, Action) ready = ("Done", true, card.End);
		if (plan.Later is { } question)
		{
			card.Keys(ready, ("Copy the question", false, () => Question(card, question, ready)));
		}
		else
		{
			card.Keys(ready);
		}
		if (!show)
		{
			return card;
		}
		card.Ended = GiveBack;
		card.SourceInitialized += delegate
		{
			nint h = new WindowInteropHelper(card).Handle;
			HwndSource.FromHwnd(h)?.AddHook(Heard);
			if (AskDesk.Qa == null)
			{
				AddClipboardFormatListener(h);   // (ends with the window)
			}
		};
		Drop();
		card.Present();
		(_card, _kept, _there) = (card, kept, there);
		return card;
	}

	private static void Question(AskCard card, string question, (string, bool, Action) ready)
	{
		if (_putting)
		{
			return;
		}
		_putting = true;
		Dispatcher ui = card.Dispatcher;
		AskSend.Work(delegate
		{
			uint there = AskDesk.Here.Put(question, null);
			ui.BeginInvoke((Action)delegate
			{
				_putting = false;
				if (_card != card)
				{
					return;
				}
				if (there == 0)
				{
					card.Says("The clipboard is busy", "Another program holds it. Try it again in a moment.");
					return;
				}
				_there = there;
				card.Says("Now press Ctrl+V for the question", Former(_kept!));
				card.Keys(ready);
			});
		});
	}

	private static nint Heard(nint window, int message, nint w, nint l, ref bool handled)
	{
		if (message == 0x031D)   // WM_CLIPBOARDUPDATE
		{
			Copied();
		}
		return 0;
	}

	// Something else was copied: that stays, and there is nothing more to paste.
	internal static void Copied()
	{
		if (!_putting && _card != null && AskDesk.Here.Now() != _there)
		{
			Drop();
		}
	}

	// The card goes and nothing is brought back.
	private static void Drop()
	{
		if (_card is { } card)
		{
			card.Ended = null;
			card.End();
		}
		Forget();
	}

	private static void GiveBack()
	{
		_card = null;
		if (_kept is not { Empty: false } kept)
		{
			Forget();
			return;
		}
		(IAskDesk desk, uint there, Dispatcher ui) = (AskDesk.Here, _there, Dispatcher.CurrentDispatcher);
		AskSend.Work(delegate
		{
			Back(desk, kept, there);
			ui.BeginInvoke((Action)delegate
			{
				if (_card == null && ReferenceEquals(_kept, kept))
				{
					Forget();
				}
			});
		});
	}

	// Another program may hold the clipboard just now: it is tried again for about half a minute, as long as our own words are still
	// there. Not on the thread of the windows.
	internal static void Back(IAskDesk desk, AskKept kept, uint there)
	{
		for (int i = 0; !kept.Empty && !desk.GiveBack(kept, there) && i < AgainMost && desk.Now() == there; i++)
		{
			Thread.Sleep(AgainMs);
		}
	}

	// The launcher ends or starts anew while something waits: nobody could bring it back afterwards. (Only a moment: this is the
	// thread of the windows.)
	internal static void Leave()
	{
		AskKept? kept = _kept;
		_kept = null;
		if (kept is { Empty: false })
		{
			AskDesk.Here.GiveBack(kept, _there, 300);
		}
	}

	private static void Forget() => (_card, _kept, _there) = (null, null, 0);

	internal static bool QaWaits => _card != null || _kept != null;

	[DllImport("user32.dll")]
	private static extern bool AddClipboardFormatListener(nint window);
}
