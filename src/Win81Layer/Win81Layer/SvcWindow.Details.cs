#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

// The right side: what one service does, how it stands and starts, what hangs on it, what happens when it fails, and its orders.
internal sealed partial class SvcWindow
{
	private string? _shownFor, _drawn;

	private SvcMore? _more;

	private List<SvcFacts.Event>? _events;

	private string? _signed;

	private bool _asksEvents;

	private int _asked;

	private StackPanel? _page;

	private TextBlock? _uses;

	private UIElement? _firstKey;

	private void FirstKey() => _firstKey?.Focus();

	// What the page shows: when any of it is different it is made again.
	private string Drawn(Svc r) => string.Join('|', r.S.State, r.S.Start, r.S.Pid, r.Exit, r.Doing, r.S.Accepts, In(r, G.Changed));

	private bool _unsaid;   // nothing was there to choose from yet

	private bool _several;   // a page for several is shown

	private void Choose()
	{
		List<Svc> all = Picked();
		_several = false;
		if (all.Count == 1 && all[0].S.Name == _shownFor && _page != null)
		{
			Follow();
			return;
		}
		if (all.Count != 1)
		{
			_asked++;
			(_shownFor, _more, _page, _uses, _firstKey) = (null, null, null, null, null);
			if (all.Count == 0)
			{
				_unsaid = !_have[_drivers ? 1 : 0];
				Nobody(_have[_drivers ? 1 : 0] && _rows.Count > 0 ? "Choose a " + (_drivers ? "driver" : "service") + " to see what it does." : "");
			}
			else
			{
				Several(all);
			}
			return;
		}
		(_events, _signed, _asksEvents) = (null, null, false);
		_shownFor = all[0].S.Name;
		Learn(all[0], 0.0);
	}

	private void Learn(Svc r, double at)
	{
		int mine = ++_asked;
		_drawn = Drawn(r);
		Off(() => _host.More(r.S), m =>
		{
			if (mine == _asked)
			{
				_more = m;
				Page(r, m);
				Scrolled = at;
				if (_signed == null && m.Mine.Length > 0)
				{
					Off(() => File.Exists(m.Mine) ? Signer.Of(m.Mine) : "The file is not there", s =>
					{
						if (_shownFor == r.S.Name)
						{
							_signed = s.Length > 0 ? Sent(s) : "Could not be read";
							if (_signature != null)
							{
								_signature.Text = _signed;
							}
						}
					});
				}
			}
		});
	}

	// Something may have moved since the page was made.
	private void Follow()
	{
		List<Svc> all = Picked();
		if (all.Count > 1)
		{
			string now = string.Join(';', all.Select(Drawn));
			if (now != _drawn)
			{
				double at = Scrolled;
				Several(all);
				Scrolled = at;
			}
			return;
		}
		if (_several)
		{
			Choose();   // (they have left the list, or all but one)
			return;
		}
		if (_shownFor == null || _all[_drivers ? 1 : 0].GetValueOrDefault(_shownFor) is not Svc r)
		{
			if (_shownFor != null || _unsaid && _have[_drivers ? 1 : 0])
			{
				Choose();
			}
			return;
		}
		if (Drawn(r) != _drawn)
		{
			Learn(r, Scrolled);
		}
		else if (_uses != null)
		{
			_uses.Text = Uses(r);
		}
	}

	// Read again although nothing in the list has changed (after a change of what happens on a failure).
	private void Forgotten()
	{
		_drawn = null;
		Follow();
	}

	private static string StateLine(Svc r, SvcMore? m) => r.Doing ?? (r.Failed ? "Ended with an error" : r.S.State switch
	{
		SvcFacts.Running => r.S.Driver ? "Loaded" : "Running", SvcFacts.Stopped => r.S.Driver ? "Not loaded" : r.Exit == 1077u && r.Automatic ? "Not started since Windows began" : "Stopped", _ => r.S.StateName
	});

	private static string Uses(Svc r)
	{
		if (r.S.Pid == 0u)
		{
			return "";
		}
		List<string> all = new List<string>();
		if (r.Since > 0L)
		{
			all.Add("since " + When(DateTime.FromFileTime(r.Since)).Replace("Today", "today").Replace("Yesterday", "yesterday"));
		}
		if (r.Memory > 0L)
		{
			all.Add(ActivityModel.Size(r.Memory));
		}
		if (r.Cpu >= 0.0)
		{
			all.Add(ActivityModel.Percent(r.Cpu));
		}
		return string.Join("  ·  ", all);
	}

	private TextBox? _signature;

	private void Page(Svc r, SvcMore m)
	{
		StackPanel p = _page = new StackPanel();
		(_signature, _uses) = (null, null);
		ServiceTable.Service s = r.S;
		p.Children.Add(Para(s.Title, 17.0, L.Ink, strong: true));
		string maker = Maker(s).Length > 0 ? Maker(s) : m.Maker;
		TextBox name = Plain(s.Name + (maker.Length > 0 ? "  ·  " + maker : ""), "Short name and maker", 12.5, L.Ink2);
		name.Margin = new Thickness(-2.0, 3.0, 0.0, 0.0);
		p.Children.Add(name);

		// how it stands
		StackPanel line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0.0, 12.0, 0.0, 0.0) };
		line.Children.Add(new Image { Source = SvcArt.State(L, r.Mood, r.Needed), Width = 16.0, Height = 16.0, Margin = new Thickness(0.0, 0.0, 8.0, 0.0), VerticalAlignment = VerticalAlignment.Center });
		line.Children.Add(Text(StateLine(r, m), 13.0, L.Ink, strong: true));
		_uses = Text(Uses(r), 12.5, L.Ink2);
		_uses.Margin = new Thickness(10.0, 0.0, 0.0, 0.0);
		line.Children.Add(_uses);
		p.Children.Add(line);
		FilesButton go = r.S.State == SvcFacts.Paused ? Push(0xE768, "Go on", "Let it go on", delegate { Orders(SvcOrder.GoOn, new List<Svc> { r }); }, r.Doing == null) : Push(0xE768, "Start", "Start it (Ctrl+Shift+S)", delegate { Orders(SvcOrder.Start, new List<Svc> { r }); }, CanStart(r));
		FilesButton stop = Push(0xE71A, "Stop", "Stop it (Ctrl+Shift+X)", delegate { Orders(SvcOrder.Stop, new List<Svc> { r }); }, CanStop(r)), again = Push(0xE72C, "Restart", "Stop it and start it again (Ctrl+Shift+R)", delegate { Orders(SvcOrder.Restart, new List<Svc> { r }); }, CanStop(r));
		p.Children.Add(Keys(go, stop, again, (r.S.Accepts & SvcFacts.TakesPause) != 0 && r.S.State == SvcFacts.Running ? Push(0xE769, "Pause", "Let it wait", delegate { Orders(SvcOrder.Pause, new List<Svc> { r }); }, r.Doing == null) : null));
		_firstKey = go.IsEnabled ? go : stop.IsEnabled ? stop : null;

		if (r.Failed)
		{
			p.Children.Add(Warned(Sentence(SvcFacts.Why((int)(r.Exit == 1066u && m.OwnExit != 0u ? 1066u : r.Exit))) + " (Error " + (r.Exit == 1066u && m.OwnExit != 0u ? m.OwnExit : r.Exit).ToString(CultureInfo.InvariantCulture) + ")", SvcArt.Mood.Bad));
		}
		if (SvcCare.Of(s) is string care)
		{
			p.Children.Add(Warned(care + (m.Locked ? " Windows lets nobody stop it." : ""), SvcArt.Mood.Half, 0xEA18));
		}
		else if (m.Locked)
		{
			p.Children.Add(Warned("Windows lets nobody stop it.", SvcArt.Mood.Half, 0xEA18));
		}
		if (m.About.Length > 0)
		{
			TextBox about = Plain(m.About, "What it does", 13.0);
			about.Margin = new Thickness(-2.0, 14.0, 0.0, 0.0);
			p.Children.Add(about);
		}

		StartsPart(p, new List<Svc> { r }, m);
		HangsPart(p, m);
		if (m.Recovery != null)
		{
			FailsPart(p, r, m.Recovery);
		}

		p.Children.Add(Head("The program"));
		_signature = Plain(_signed ?? "…", "Signature");
		string file = m.Mine.Length > 0 ? m.Mine : s.File;
		p.Children.Add(Lines(
			file.Length > 0 ? Line("File", Soft(file)) : null, maker.Length > 0 ? Line("Made by", maker + (m.Version.Length > 0 ? ", " + m.Version : "")) : null, m.Mine.Length > 0 ? Line("Signature", _signature) : null,
			s.Driver ? null : Line("Runs as", AccountOf(m.Account)), m.Command.Length > 0 && !m.Command.Trim('"').Equals(file, StringComparison.OrdinalIgnoreCase) ? Line("Command", Soft(m.Command)) : null, m.Kind.Length > 0 ? Line("Kind", m.Kind + (s.Group.Length > 0 ? ", group " + s.Group : "")) : null,
			s.Pid != 0u ? Line("Process", ProcessOf(s)) : null));
		p.Children.Add(Keys(Push(0xE838, "Show file", "Show its file in its folder", delegate { ToFile(file); }, file.Length > 0), Push(0xE8A7, "Registry", "Open its key in Registry", delegate { ToKey(r); }, true), s.Driver ? null : Push(0xE9D9, "Process", "Show its process in Activity", delegate { ToProcess(r); }, s.Pid != 0u)));

		EventsPart(p, r);
		Pages(p);
	}

	private string ProcessOf(ServiceTable.Service s)
	{
		int others = Mine.Count(o => o.S.Pid == s.Pid) - 1;
		return s.Pid.ToString(CultureInfo.InvariantCulture) + (others > 0 ? ", shared with " + RegText.Many(others, "other", "others") : "");
	}

	internal static string AccountOf(string a) => a.Length == 0 ? "The one who is signed in" : a.ToLowerInvariant() switch
	{
		"localsystem" or @".\localsystem" or @"nt authority\system" => "The system itself, with all rights", @"nt authority\localservice" => "Local service, with few rights", @"nt authority\networkservice" => "Network service, with few rights", _ => a
	};

	// ----- how it starts

	private void StartsPart(StackPanel p, List<Svc> all, SvcMore? m)
	{
		bool drivers = all[0].S.Driver, one = all.Count == 1;
		p.Children.Add(Head(one ? "How it starts" : "How they start"));
		string? left = one ? SvcCare.Left(all[0].S) : null;
		if (left != null || one && Array.IndexOf(ServiceTable.StartWords, all[0].S.Start) < 0)
		{
			p.Children.Add(Lines(Line("Starts", all[0].S.Start == "With Windows" ? "With Windows itself" : WordOf(all[0].S.Start)), Under(left ?? "Windows starts it in its own way.")));
		}
		else
		{
			StackPanel ticks = new StackPanel { Margin = new Thickness(12.0, 5.0, 8.0, 5.0) };
			foreach (ServiceTable.Starts to in Enum.GetValues<ServiceTable.Starts>())
			{
				if (drivers && to == ServiceTable.Starts.Later)
				{
					continue;
				}
				string word = ServiceTable.StartWords[(int)to];
				RegTick t = new RegTick(L, WordOf(word) + to switch { ServiceTable.Starts.Automatic => ", with Windows", ServiceTable.Starts.Later => ", when Windows has settled", ServiceTable.Starts.ByHand => ", when a program needs it", _ => ", it cannot be started" }, all.All(r => r.S.Start == word), round: true);
				t.Checked += delegate { Starts(all, to); };
				ticks.Children.Add(t);
			}
			p.Children.Add(Lines(ticks));
		}
		if (m != null)
		{
			if (m.Starters.Length > 0)
			{
				p.Children.Add(Quiet("Windows starts it when " + string.Join(", or when ", m.Starters) + "."));
			}
			if (m.Stoppers.Length > 0)
			{
				p.Children.Add(Quiet("Windows stops it when " + string.Join(", or when ", m.Stoppers) + "."));
			}
		}
		if (one ? _before.TryGetValue(all[0].S.Book, out ServiceTable.Starts was) : false)
		{
			p.Children.Add(Back("Changed here. Before: " + WordOf(ServiceTable.StartWords[(int)was]).ToLowerInvariant() + ".", delegate { Starts(all, was); }, "Put back how it started"));
		}
	}

	private static string WordOf(string start) => start == ServiceTable.StartWords[1] ? "Automatic, a little later" : start;

	// ----- what hangs on what

	private void HangsPart(StackPanel p, SvcMore m)
	{
		SvcLink Link((string Name, string Title, int State) n) => n.Name.StartsWith('+')
			? new SvcLink(L, SvcArt.Sign(L, 0xE8B7), n.Title, "", n.Title, delegate { }) { IsEnabled = false }
			: new SvcLink(L, SvcArt.State(L, n.State == SvcFacts.Running ? SvcArt.Mood.Runs : n.State is SvcFacts.Stopped or 0 ? SvcArt.Mood.Rest : SvcArt.Mood.Half, false), n.Title, n.State == 0 ? "not there" : "", n.Title + "\n" + n.Name + "\nShow it", delegate { Reveal(n.Name); }, far: true);
		if (m.Needs.Length > 0)
		{
			p.Children.Add(Head("It needs"));
			p.Children.Add(Lines(m.Needs.Select(n => (UIElement?)Link(n)).ToArray()));
		}
		if (m.NeededBy.Length > 0)
		{
			p.Children.Add(Head(m.NeededBy.Length == 1 ? "One that needs it" : "These need it"));
			p.Children.Add(Folded(m.NeededBy.Select(n => (UIElement?)Link(n)).ToArray(), 6));
		}
	}

	// ----- when it fails

	private static readonly int[] Waits = { 0, 5000, 30000, 60000, 300000, 600000 };

	private static readonly int[] Resets = { 3600, 86400, 604800, SvcRecovery.Never };

	private void FailsPart(StackPanel p, Svc r, SvcRecovery now)
	{
		p.Children.Add(Head("If it fails"));
		bool can = SvcCare.Left(r.S) == null;
		UIElement Time(string word, int i)
		{
			(int kind, int wait) = now.At(i);
			string text = SvcRecovery.WordOf(kind);
			return Line(word, can ? Drop(text, word + ": " + text, () => Menu(
				TaskbarContextMenu.Check("Do nothing", kind == SvcRecovery.Nothing, delegate { Fails(r, now.With(i, SvcRecovery.Nothing)); }), TaskbarContextMenu.Check("Start it again", kind == SvcRecovery.Again, delegate { Fails(r, now.With(i, SvcRecovery.Again)); }),
				TaskbarContextMenu.Check("Run a program…", kind == SvcRecovery.Program, delegate { AskProgram(r, now, i); }), TaskbarContextMenu.Check("Restart the PC…", kind == SvcRecovery.Reboot, delegate { Ask("The whole PC restarts when " + r.S.Title + " fails. Open work that is not saved is lost then.", ("Restart the PC then", delegate { Fails(r, now.With(i, SvcRecovery.Reboot)); })); }))) : Plain(text, word));
		}
		UIElement? more = null, count = null;
		if (now.Any)
		{
			int wait = new[] { now.At(0), now.At(1), now.At(2) }.First(a => a.Kind != SvcRecovery.Nothing).Wait;
			more = Line("Waits", can ? Drop(Sent(SvcRecovery.Span(wait)), "How long it waits first", () => Menu(Waits.Select(w => (object)TaskbarContextMenu.Check(Sent(SvcRecovery.Span(w)), w == wait, delegate { Fails(r, Waiting(now, w)); })).ToArray())) : Plain(Sent(SvcRecovery.Span(wait)), "Waits"));
			count = Line("Forgets", can ? Drop(Sent(SvcRecovery.ResetWord(now.Reset)), "When a failure is forgotten and it counts as the first time again", () => Menu(Resets.Select(x => (object)TaskbarContextMenu.Check(Sent(SvcRecovery.ResetWord(x)), x == now.Reset, delegate { SvcRecovery to = now.Copy(); to.Reset = x; Fails(r, to); })).ToArray())) : Plain(Sent(SvcRecovery.ResetWord(now.Reset)), "Forgets"));
		}
		p.Children.Add(Lines(Time("First time", 0), Time("Second time", 1), Time("After that", 2), more, count, now.Command.Length > 0 && now.Acts.Any(a => a.Kind == SvcRecovery.Program) ? Line("Program", Soft(now.Command)) : null));
		if (now.Any && can)
		{
			RegTick t = new RegTick(L, "Also when it stops by itself and reports an error", now.Errors) { Margin = new Thickness(1.0, 6.0, 0.0, 0.0) };
			void Turn()
			{
				SvcRecovery to = now.Copy();
				to.Errors = t.IsChecked == true;
				Fails(r, to);
			}
			t.Checked += delegate { Turn(); };
			t.Unchecked += delegate { Turn(); };
			p.Children.Add(t);
		}
		if (_beforeFail.TryGetValue(r.S.Name, out SvcRecovery? was))
		{
			p.Children.Add(Back("Changed here. Before: " + was.Words.ToLowerInvariant() + ".", delegate { Fails(r, was); }, "Put back what happens when it fails"));
		}
	}

	private static string Sent(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s.Substring(1);

	private static SvcRecovery Waiting(SvcRecovery now, int wait)
	{
		SvcRecovery to = now.Copy();
		to.Acts = new[] { now.At(0), now.At(1), now.At(2) }.Select(a => (a.Kind, a.Kind == SvcRecovery.Nothing ? 0 : wait)).ToArray();
		return to;
	}

	// ----- what Windows wrote down

	private void EventsPart(StackPanel p, Svc r)
	{
		DockPanel head = new DockPanel { Margin = new Thickness(0.0, 20.0, 0.0, 7.0), MinHeight = 28.0 };
		TextBlock word = Para("Last events", 13.0, L.Ink, strong: true);
		word.VerticalAlignment = VerticalAlignment.Center;
		FilesButton show = Word(_events == null ? _asksEvents ? "Reading…" : "Show" : "Read again", delegate { ReadEvents(r); }, name: "Read its last events from the log of Windows");
		show.IsEnabled = !_asksEvents;
		DockPanel.SetDock(show, Dock.Right);
		head.Children.Add(show);
		head.Children.Add(word);
		p.Children.Add(head);
		if (_events is { Count: 0 })
		{
			p.Children.Add(Quiet("Windows has nothing about it in its log."));
		}
		else if (_events != null)
		{
			p.Children.Add(Written(_events));
		}
	}

	internal Func<string, string, List<SvcFacts.Event>>? QaEvents;

	internal void ReadEvents(Svc r)
	{
		if (_more == null)
		{
			return;
		}
		_asksEvents = true;
		double at = Scrolled;
		Page(r, _more);
		Scrolled = at;
		Off(() => (QaEvents ?? ((n, t) => SvcFacts.Events(n, t)))(r.S.Name, r.S.Title), all =>
		{
			_asksEvents = false;
			if (_shownFor == r.S.Name && _more != null)
			{
				_events = all;
				double now = Scrolled;
				Page(r, _more);
				Scrolled = now;
			}
		});
	}

	// ----- several at once

	private void Several(List<Svc> all)
	{
		(_drawn, _several) = (string.Join(';', all.Select(Drawn)), true);
		StackPanel p = new StackPanel();
		int run = all.Count(r => r.S.State == SvcFacts.Running), failed = all.Count(r => r.Failed);
		p.Children.Add(Para(all.Count.ToString(CultureInfo.CurrentCulture) + (_drivers ? " drivers" : " services"), 17.0, L.Ink, strong: true));
		p.Children.Add(Para(run + " running, " + (all.Count - run) + " not" + (failed > 0 ? ", " + failed + " of them failed" : ""), 12.5, L.Ink2, above: 3.0));
		FilesButton start = Push(0xE768, "Start", "Start those that do not run (Ctrl+Shift+S)", delegate { Orders(SvcOrder.Start, all); }, all.Any(CanStart)), stop = Push(0xE71A, "Stop", "Stop those that run (Ctrl+Shift+X)", delegate { Orders(SvcOrder.Stop, all); }, all.Any(CanStop));
		p.Children.Add(Keys(start, stop, Push(0xE72C, "Restart", "Stop those that run and start them again (Ctrl+Shift+R)", delegate { Orders(SvcOrder.Restart, all); }, all.Any(CanStop))));
		_firstKey = start.IsEnabled ? start : stop;
		int needed = all.Count(r => r.Needed), others = all.Count(r => !r.S.OfWindows);
		if (needed > 0)
		{
			p.Children.Add(Warned(needed == all.Count && !all.Any(r => ServiceTable.Wireless(r.S)) ? "Windows needs all of them." : Cares(all.Where(r => r.Needed), static r => r.S.Title), SvcArt.Mood.Half, 0xEA18));
		}
		if (all.Any(r => SvcCare.Left(r.S) == null))
		{
			StartsPart(p, all, null);
		}
		if (all.Any(r => In(r, G.Changed)))
		{
			p.Children.Add(Back(RegText.Many(all.Count(r => In(r, G.Changed)), "was", "were") + " changed here.", delegate { PutBack(all); }, "Put back those that were changed here"));
		}
		p.Children.Add(Head("The chosen ones"));
		p.Children.Add(Folded(all.Select(r => (UIElement?)new SvcLink(L, SvcArt.State(L, r.Mood, r.Needed), r.S.Title, r.State, r.S.Title + "\nShow only this one", delegate { Reveal(r.S.Name); }, far: true)).ToArray(), 12));
		Pages(p);
	}
}
