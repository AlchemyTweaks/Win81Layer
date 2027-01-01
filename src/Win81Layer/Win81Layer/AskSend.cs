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

	internal static void Words(string words)
	{
		if (AskWho.Now is { } who && words.Trim().Length > 0)
		{
			Open(who, words, Array.Empty<string>());
		}
	}

	internal static void Files(IReadOnlyList<string> picked)
	{
		if (AskWho.Now is not { } who)
		{
			return;
		}
		// (only now, on the click: a menu has to open at once)
		string[] files = picked.Where(p => AskWho.Fits(p) && File.Exists(p)).ToArray();
		if (files.Length > 0)
		{
			Open(who, "", files);
		}
	}

	private static void Open(AskView.Service who, string words, string[] files)
	{
		foreach (AskAssistant old in SmallApp.All<AskAssistant>().ToArray())
		{
			old.Close();
		}
		// It stays above the program it was asked from, and goes with it. (Quick Search and menus go by themselves: they own nothing.)
		Window? from = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible && w is NotesWindow or PhotosWindow or FilesWindow);
		AskAssistant ask = new AskAssistant(who, words, files);
		if (from != null)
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
	internal static void Go(AskPlan plan, Action<string?> done)
	{
		IAskDesk desk = AskDesk.Here;
		if (!plan.Waits)
		{
			desk.Open(plan.Link, plan.InApp);
			done(null);
			return;
		}
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		AskKept? before = AskWait.Hand();
		Work(delegate
		{
			AskKept kept = before ?? desk.Keep();
			uint there = desk.Put(plan.Words, plan.Files);
			if (there == 0)
			{
				ui.BeginInvoke((Action)(() => done("Another program holds the clipboard. Try it again in a moment.")));
				return;
			}
			desk.Open(plan.Link, plan.InApp);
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

	// A second question before the first one was pasted: what was there at the very beginning goes along.
	internal static AskKept? Hand()
	{
		if (_card is not { } card || _kept is not { } kept)
		{
			return null;
		}
		bool ours = AskDesk.Here.Now() == _there;
		card.Ended = null;
		card.End();
		Forget();
		return ours ? kept : null;
	}

	internal static string Former(AskKept kept) => !kept.Empty ? "Done brings back what you had copied before." : kept.Secret ? "What was copied before was marked as private. It is not kept." : kept.Lost ? "What was copied before could not be kept." : "";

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
		card.Present();
		(_card, _kept, _there) = (card, kept, there);   // (after Present: it ends the card before it)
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
		if (!_putting && _card is { } card && AskDesk.Here.Now() != _there)
		{
			card.Ended = null;
			card.End();
			Forget();
		}
	}

	private static void GiveBack()
	{
		if (_kept is { Empty: false } kept)
		{
			uint there = _there;
			AskSend.Work(() => AskDesk.Here.GiveBack(kept, there));
		}
		Forget();
	}

	private static void Forget() => (_card, _kept, _there) = (null, null, 0);

	internal static bool QaWaits => _card != null || _kept != null;

	[DllImport("user32.dll")]
	private static extern bool AddClipboardFormatListener(nint window);
}
