#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;

namespace Win81Layer;

// What the notepad knows about the text in it: what was pasted, what can be done with such a text, and a word about it. Nothing
// that is in a note is ever started or taken over into the registry from here.
internal sealed partial class NotesWindow
{
	private bool Knows => Kept("knows") != "0";

	private bool Tidies => Kept("tidies") == "1";

	// ----- pasting

	// True: it is in the text. Into a note without a file and without a second line it goes letter for letter, and the note takes
	// over how its lines end.
	private bool Pastes(NotesTab t, string s)
	{
		if (t.Editor is not { Document: { } d } e || t.Path != null)
		{
			return false;
		}
		int from = e.SelectionStart, length = e.SelectionLength;
		bool most = (long)s.Length * 2L > d.TextLength - length + s.Length;
		bool alone = length == d.TextLength || d.LineCount == 1 || e.TextArea.Selection.Segments.Count() < 2 && d.GetLineByOffset(from + length).LineNumber - d.GetLineByOffset(from).LineNumber + 1 == d.LineCount;
		NotesEnds ends = NotesEnds.Of(s);
		if (alone && ends.Lines > 1)
		{
			using (d.RunUpdate())
			{
				if ((t.Ending, t.Mixed) != (ends.Main, ends.Mixed))
				{
					Turns(t, d, ends.Main, ends.Mixed);
				}
				e.PutRaw(s);
			}
			(t.Ending, t.Mixed) = (ends.Main, ends.Mixed);
		}
		else
		{
			e.Put(s);
		}
		if (most)
		{
			Recognise(t);
		}
		return true;
	}

	// Only a note that has no file yet, and never again once the user has said himself what it is.
	private void Recognise(NotesTab t, bool quiet = false)
	{
		if (!Knows || t.Path != null || !(t.Language.Length == 0 || t.Known) || t.Editor?.Document is not { } d)
		{
			return;
		}
		string head = d.GetText(0, Math.Min(d.TextLength, NotesKind.Looks + 1));
		Task<NotesKind.Guess> work = Task.Run(() => NotesKind.Of(head));
		if (work.Wait(40))
		{
			Take(work.Result.Form);
			return;
		}
		work.ContinueWith(r => Dispatcher.BeginInvoke((Action)delegate
		{
			if (r.IsCompletedSuccessfully && !IsOver && t.Editor?.Document == d && t.Path == null && (t.Language.Length == 0 || t.Known))
			{
				Take(r.Result.Form);
			}
		}));

		void Take(NotesForm form)
		{
			string language = NotesKind.Language(form);
			Speaks(t, language.Length == 0 ? "" : "?" + language);
			if (language.Length == 0 || quiet || t != _tab)
			{
				Hush();
				return;
			}
			if (Tidies && Tidier(language) != null)
			{
				Tidy(offers: true);
				return;
			}
			Offer(t, NotesKind.Words(language));
		}
	}

	// The language of a tab: "": by its name, "-": none, "?..": as it was recognised, else as the user said.
	private void Speaks(NotesTab t, string language)
	{
		if (t.Language != language)
		{
			t.Language = language;
			t.TitleAt = -1L;
			Comfort(t);
			KeepLater();
		}
		Titles();
		Footing();
	}

	private static string Start(TextDocument d, int most = 4000) => d.GetText(0, Math.Min(most, d.TextLength));

	// The one or two most useful things to do with what was just pasted.
	private void Offer(NotesTab t, string word)
	{
		if (t.Editor?.Document is not { } d)
		{
			return;
		}
		string ending = NotesKind.Ending(t.Kind, d.GetText(0, Math.Min(d.TextLength, NotesKind.Looks + 1)));
		(string, string, Action) save = ("Save as " + ending, "Save as " + ending + " (Ctrl+S)", () => _ = SaveAs(t));
		(string, string, Action) tidy = ("Tidy", "Tidy (Shift+Alt+F)", () => Tidy());
		(string, string, Action) check = ("Check", "Check for mistakes (F8)", () => Check());
		string start = Start(d);
		(string, string, Action)[] acts = t.Kind switch
		{
			"Registry" when !NotesReg.HasHead(start) => new[] { ("Add header", "Put the first line of a registry file in front", AddHead), save },
			"Registry" => new[] { tidy, ("Undo file", "Make the file that puts everything back as it is now", MakeUndo) },
			"Batch" when !NotesScript.HasEchoOff(start) => new[] { ("Add @echo off", "Put @echo off in front", AddEchoOff), save },
			"Batch" or "PowerShell" => new[] { check, save },
			"Json" when ending == ".jsonl" => new[] { ("As one list", "One list of all the entries", () => Shape(NotesJson.ToList)), check },
			"Json" or "XML" => d.LineCount < 3 ? new[] { tidy, check } : new[] { tidy, ("One line", "All in one line", (Action)(() => Shape(t.Kind == "XML" ? NotesXml.Flat : NotesJson.Flat))) },
			"CSV" => new[] { ("Align columns", "Columns below each other (Shift+Alt+F)", () => Tidy()), save },
			"Log" => new[] { ("Errors and warnings", "Only the lines with errors and warnings, in a new tab", Troubles), save },
			_ => ending.Length > 0 ? new[] { save } : Array.Empty<(string, string, Action)>()
		};
		Tell(word, stays: false, acts);
	}

	// ----- one quiet line over the foot of the page

	private Border? _tell;

	private bool _tellStays;

	private DispatcherTimer? _tellSoon;

	private Spring? _tellMoves;

	// It takes no key away from the text. stays: until it is closed (what a check has found).
	private void Tell(string text, bool stays, params (string Word, string Name, Action Act)[] acts)
	{
		Drop_();
		if (IsOver || _page == null)
		{
			return;
		}
		EndSay();
		bool round = Mac || Kind == StyleKind.Windows11;
		double high = Mac ? 36.0 : 34.0, edge = Mac ? 4.0 : Kind == StyleKind.Windows11 ? 3.0 : 4.0;
		DockPanel row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
		StackPanel buttons = Row();
		foreach ((string word, string name, Action act) in acts)
		{
			FilesButton b = new FilesButton(L, 0, word, name, delegate
			{
				if (!_tellStays)
				{
					Hush();
				}
				act();
			}) { Height = high - 2.0 * edge, VerticalAlignment = VerticalAlignment.Center };
			buttons.Children.Add(new Border { Width = 1.0, Height = 14.0, Background = L.Line, Margin = new Thickness(2.0, 0.0, 2.0, 0.0), SnapsToDevicePixels = true });
			buttons.Children.Add(b);
		}
		if (stays)
		{
			FilesButton x = new FilesButton(L, 0xE711, "", "Close (Esc)", Hush) { SignSize = 10.0, Height = high - 2.0 * edge, VerticalAlignment = VerticalAlignment.Center };
			buttons.Children.Add(x);
		}
		TextBlock t = Text(text, 13.0, L.Ink);
		t.Margin = new Thickness(Mac ? 12.0 : 10.0, 0.0, acts.Length > 0 || stays ? 8.0 : 12.0, 0.0);
		t.ToolTip = text.Length > 60 ? text : null;
		DockPanel.SetDock(buttons, Dock.Right);
		row.Children.Add(buttons);
		row.Children.Add(t);
		_tell = new Border
		{
			Child = row, MinHeight = high, Padding = new Thickness(edge - 1.0), Background = L.Pal.Card, BorderBrush = Mac && !L.Pal.HighContrast ? L.Rim : L.Pal.CardBorder, BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(Kind switch { StyleKind.Mac => high / 2.0, StyleKind.Windows11 => 7.0, StyleKind.Windows7 => 3.0, _ => 0.0 }),
			HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16.0, 0.0, 16.0, round ? 12.0 : 10.0)
		};
		AutomationProperties.SetName(_tell, text);
		AutomationProperties.SetLiveSetting(_tell, AutomationLiveSetting.Polite);
		_tellStays = stays;
		_page.Children.Add(_tell);
		if (!stays)
		{
			if (_tellSoon == null)
			{
				_tellSoon = new DispatcherTimer(DispatcherPriority.Background);
				base.Closed += delegate { Drop_(); };   // (a timer that waits would keep the closed window)
				_tellSoon.Tick += delegate
				{
					_tellSoon.Stop();
					if (_tell is { IsMouseOver: true })
					{
						_tellSoon.Interval = TimeSpan.FromSeconds(3.0);
						_tellSoon.Start();
						return;
					}
					Hush();
				};
			}
			_tellSoon.Interval = TimeSpan.FromSeconds(9.0);
			_tellSoon.Start();
		}
		_tellMoves = new Spring(Motion.Enabled && IsVisible ? 0.0 : 1.0, 0.26, 0.9, 0.004);
		_tellMoves.Go(1.0, MacSprings.Of27.Move);
		if (Motion.Still && _tellMoves.Value < 1.0)
		{
			_tellMoves.Fade(1.0, MacSprings.Of27.FadeIn);
		}
		if (_tellMoves.Value < 1.0)
		{
			TellAt(0.0);
			Frames.Run(TellMoves);
		}
	}

	private void TellAt(double k)
	{
		if (_tell != null)
		{
			_tell.Opacity = Math.Clamp(k * 1.4, 0.0, 1.0);
			_tell.RenderTransform = k == 1.0 || Motion.Still ? null : new TranslateTransform(0.0, (1.0 - k) * 12.0);
		}
	}

	private bool TellMoves(double dt)
	{
		if (_tell == null || _tellMoves == null)
		{
			return false;
		}
		bool more = _tellMoves.Step(dt) && IsVisible;
		TellAt(more ? _tellMoves.Value : _tellMoves.Target);
		if (!more && _tellMoves.Target == 0.0)
		{
			Drop_();
		}
		return more;
	}

	private void Hush()
	{
		_tellSoon?.Stop();
		if (_tell == null)
		{
			return;
		}
		_faults = null;
		if (!Motion.Enabled || !IsVisible || _tellMoves == null)
		{
			Drop_();
			return;
		}
		_tell.IsHitTestVisible = false;
		_tellMoves.Go(0.0, MacSprings.Of27.Move);
		if (Motion.Still)
		{
			_tellMoves.Fade(0.0, MacSprings.Of27.FadeOut);
		}
		Frames.Run(TellMoves);
	}

	private void Drop_()
	{
		_tellSoon?.Stop();
		if (_tell != null)
		{
			Frames.Stop(TellMoves);
			(_tell.Parent as Panel)?.Children.Remove(_tell);
			(_tell, _tellMoves) = (null, null);
		}
	}

	private bool Tells => _tell is { IsHitTestVisible: true };

	// True: this key was for the line.
	private bool Hears(Key key)
	{
		if (!Tells || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.System or Key.CapsLock or Key.NumLock)
		{
			return false;
		}
		if (_tellStays && key != Key.Escape)
		{
			return false;
		}
		Hush();
		return key == Key.Escape;
	}

	// (the card and the line have one place between them)
	private new void Say(string text, double seconds = 4.0)
	{
		Drop_();
		_faults = null;
		base.Say(text, seconds);
	}

	private new void Ask(string text, params (string Word, Action Act)[] answers)
	{
		Drop_();
		_faults = null;
		base.Ask(text, answers);
	}

	private void EndSay()
	{
		if (QaCard.Length > 0 && !IsKeyboardFocusWithinCard())
		{
			EndAsk();
		}

		bool IsKeyboardFocusWithinCard() => Keyboard.FocusedElement is FilesButton;
	}

	// ----- doing something with the text

	internal Task Working { get; private set; } = Task.CompletedTask;

	// What is selected becomes something else, or the whole text: one step back. lines: whole lines only. A long text is worked on off
	// this thread, and if it was typed on meanwhile nothing happens. only: this part, whatever is selected. after: what is said then,
	// instead of the word of the act.
	private void Work(Func<string, bool, NotesMade> make, bool lines = false, bool all = false, (int From, int To)? only = null, Action<NotesMade>? after = null)
	{
		NotesTab t = _tab;
		if (_shown is not { IsReadOnly: false, Document: { } d } e)
		{
			return;
		}
		bool some = only != null || e.SelectionLength > 0 && !all;
		(int from, int to) = only ?? (!some ? (0, d.TextLength) : lines ? e.Whole : (e.SelectionStart, e.SelectionStart + e.SelectionLength));
		some = to - from < d.TextLength;
		string text = d.GetText(from, to - from);
		NotesEnding ending = t.Ending;
		if (text.Length < 300_000)
		{
			Take(Go());
			return;
		}
		ITextSourceVersion version = d.Version;
		Working = Later(Task.Run(Go), r =>
		{
			if (t.Editor?.Document != d || t != _tab)
			{
				return;
			}
			if (d.Version.CompareAge(version) != 0)
			{
				Say("The text was changed meanwhile, so nothing was done.");
				return;
			}
			Take(r);
		});

		NotesMade Go()
		{
			NotesMade m = make(text, some);
			return m.Text == null || m.Ends ? m : m with { Text = NotesEnds.Made(m.Text, ending) };
		}

		void Take(NotesMade m)
		{
			if (m.Text == null)
			{
				if (m.At >= 0)
				{
					Faults(new List<NotesFault> { new NotesFault(from + m.At, m.Word ?? "") });
				}
				else
				{
					Say(Sentence(m.Word ?? ""));
				}
				return;
			}
			bool same = m.Text == text;
			if (!same)
			{
				Put(e, d, from, to - from, m.Text, some, t);
			}
			if (after != null)
			{
				after(m);
			}
			else if (m.Word != null || same)
			{
				Say(m.Word ?? "It is so already.", m.Word == null ? 2.5 : 4.0);
			}
			else
			{
				Hush();
			}
		}
	}

	private static void Put(NotesEditor e, TextDocument d, int from, int length, string text, bool some, NotesTab t)
	{
		if (some)
		{
			e.Pause();
			d.Replace(from, length, text);
			e.Choose(from, text.Length);
			return;
		}
		// the same line stays in sight, as far as there still is one
		TextLocation at = e.TextArea.Caret.Location;
		double top = e.VerticalOffset;
		e.TextArea.ClearSelection();
		e.Become(text);
		e.TextArea.Caret.Location = new TextLocation(Math.Min(at.Line, d.LineCount), at.Column > d.GetLineByNumber(Math.Min(at.Line, d.LineCount)).Length + 1 ? 1 : at.Column);
		e.ScrollToVerticalOffset(top);
	}

	private Task Later<T>(Task<T> work, Action<T> then)
	{
		return work.ContinueWith(r => Dispatcher.BeginInvoke((Action)delegate
		{
			if (IsOver)
			{
				return;
			}
			if (r.IsCompletedSuccessfully)
			{
				then(r.Result);
				return;
			}
			Logger.Log("Notes: " + r.Exception?.InnerException?.GetType().Name);
			Say(r.Exception?.InnerException is OutOfMemoryException ? "There is not enough memory for that." : "That did not work.");
		}), TaskScheduler.Default).Unwrap_();
	}

	private static string Sentence(string s) => s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s.Substring(1) + (s[^1] is '.' or '?' or '!' ? "" : ".");

	// A text of its own in a tab of its own.
	private NotesTab Gives(string text, string language, string? word, NotesEnding ending = NotesEnding.Crlf)
	{
		NotesTab t = NewTab(NotesEnds.Made(text, ending));
		Speaks(t, language.Length == 0 ? "" : "?" + language);
		if (word != null)
		{
			Say(word, 6.0);
		}
		return t;
	}

	// ----- tidy

	private static Func<string, bool, NotesMade>? Tidier(string language) => language switch
	{
		"Registry" => NotesReg.Tidy,
		"Json" => (s, _) => NotesJson.Tidy(s),
		"XML" => (s, _) => NotesXml.Tidy(s),
		"Batch" => (s, _) => NotesScript.IndentBatch(s),
		"PowerShell" => (s, _) => NotesScript.IndentShell(s),
		_ => null
	};

	// Which part is meant: the lines that are selected, or null for all of it. A word that is selected, as after finding, does not mean
	// "only this", a line of a registry file is nothing without the ones it goes on in, and a piece of a table or of XML can begin
	// inside of a value.
	private (int From, int To)? Part(string kind)
	{
		if (_shown is not { SelectionLength: > 0, Document: { } d } e || kind is "XML" or "CSV")
		{
			return null;
		}
		(int from, int to) = e.Whole;
		return e.SelectionLength < to - from && d.GetLineByOffset(from).EndOffset == to ? null : kind == "Registry" ? NotesReg.Whole(d.Text, from, to) : (from, to);
	}

	private void Shape(Func<string, NotesMade> make) => Work((s, _) => make(s), all: true, only: Part(_tab.Kind));

	internal void Tidy(bool offers = false)
	{
		NotesTab t = _tab;
		string kind = t.Kind;
		if (kind == "CSV" && !offers)
		{
			Work((s, _) => NotesTable.Align(s), all: true);
			return;
		}
		if (kind.Length == 0)
		{
			kind = Meant(t);
			if (t.Kind == "CSV")
			{
				Tidy();
				return;
			}
		}
		if (Tidier(kind) is not { } act)
		{
			Say(kind.Length == 0 ? "Tidy is for registry files, batch, PowerShell, JSON, XML and tables." : "There is no tidy for " + NotesColours.Shown(kind) + ".");
			return;
		}
		if (!offers)
		{
			(int From, int To)? part = Part(kind);
			// (how deep a line of a script stands is only seen from the top)
			if (part is var (from, to) && kind is "Batch" or "PowerShell")
			{
				Work((s, _) => kind == "Batch" ? NotesScript.IndentBatch(s, from, to) : NotesScript.IndentShell(s, from, to), all: true);
				return;
			}
			Work(act, all: true, only: part);
			return;
		}
		// (what was just pasted: when it cannot be done it is only said what it is)
		ITextSourceVersion? was = t.Editor?.Document.Version;
		Work((s, some) => act(s, some) is { Text: not null } m ? m : new NotesMade(s, Ends: true), all: true, after: m =>
		{
			Offer(t, NotesKind.Words(kind));
			if (was != null && t.Editor?.Document.Version is { } now && now.BelongsToSameDocumentAs(was) && now.CompareAge(was) != 0 && Tells)
			{
				Tell(NotesKind.Words(kind) + ", tidied", stays: false, ("Undo", "As it was pasted (Ctrl+Z)", () => t.Editor?.Undo()));
			}
		});
	}

	// A text nobody has said anything about can still be one of them, and one with a mistake in it is not recognised.
	private string Meant(NotesTab t)
	{
		if (t.Path == null && t.Language.Length == 0 && !t.Blank)
		{
			Recognise(t, quiet: true);
		}
		return t.Kind.Length > 0 || t.Language == "-" || t.Editor?.Document is not { } d ? t.Kind : NotesKind.Meant(Start(d, 400));
	}

	// ----- mistakes

	private (TextDocument Of, List<(TextAnchor At, string Why)> All)? _faults;

	private int _fault;

	internal void Check()
	{
		if (_shown?.Document is not { } d)
		{
			return;
		}
		if (_faults is { } known && known.Of == d && Tells && known.All.Count > 1)
		{
			ShowFault(_fault + 1);
			return;
		}
		NotesTab t = _tab;
		string kind = t.Kind, text = d.Text;
		kind = kind.Length == 0 ? Meant(t) : kind;
		string good = "";
		Func<List<NotesFault>>? look = kind switch
		{
			"Registry" => () => NotesReg.Check(text, out good),
			"Batch" => () => NotesScript.CheckBatch(text, out good),
			"PowerShell" => () => NotesScript.CheckShell(text, out good),
			"Json" => () => One(NotesJson.Check(text)),
			"XML" => () => One(NotesXml.Check(text)),
			"CSV" => () => NotesTable.Check(text, out good),
			_ => null
		};
		if (look == null)
		{
			Say("The check is for registry files, batch, PowerShell, JSON, XML and tables.");
			return;
		}
		if (text.Length < 300_000)
		{
			Take(look());
			return;
		}
		ITextSourceVersion version = d.Version;
		Working = Later(Task.Run(look), r =>
		{
			if (_shown?.Document == d && d.Version.CompareAge(version) == 0)
			{
				Take(r);
			}
		});

		List<NotesFault> One(NotesMade m)
		{
			good = m.Word ?? "";
			return m.Text != null ? new List<NotesFault>() : new List<NotesFault> { new NotesFault(Math.Max(0, m.At), m.Word ?? "") };
		}

		void Take(List<NotesFault> all)
		{
			if (kind == "Batch" && (t.Ending != NotesEnding.Crlf || t.Mixed))
			{
				all.Add(new NotesFault(0, "the lines do not all end as in Windows, and then cmd can miss a label (change it at the foot)"));
			}
			if (all.Count == 0)
			{
				Say(good, 5.0);
				return;
			}
			Faults(all);
		}
	}

	private void Faults(List<NotesFault> all)
	{
		if (_shown?.Document is not { } d)
		{
			return;
		}
		_faults = (d, all.Take(1000).Select(f => (d.CreateAnchor(Math.Clamp(f.At, 0, d.TextLength)), f.Why)).ToList());
		ShowFault(0);
	}

	private void ShowFault(int i)
	{
		if (_faults is not { } f || _shown is not { } e || e.Document != f.Of)
		{
			return;
		}
		_fault = i = (i + f.All.Count) % f.All.Count;
		(TextAnchor at, string why) = f.All[i];
		int offset = at.IsDeleted ? 0 : Math.Min(at.Offset, f.Of.TextLength);
		TextLocation place = f.Of.GetLocation(offset);
		e.TextArea.ClearSelection();
		e.CaretOffset = offset;
		Middle_(e);
		CultureInfo c = CultureInfo.CurrentCulture;
		string text = $"Line {place.Line.ToString("N0", c)}, column {place.Column.ToString("N0", c)}: {why}";
		if (f.All.Count == 1)
		{
			Tell(text, stays: true);
		}
		else
		{
			Tell(text, stays: true, ($"Next, {(i + 1).ToString("N0", c)} of {f.All.Count.ToString("N0", c)}", "The next mistake (F8)", () => ShowFault(_fault + 1)));
		}
		_faults = f;
		ToWork();
	}

	// ----- each kind

	private void AddHead() => Work((s, _) => NotesReg.WithHead(s), all: true);

	private void AddEchoOff() => Work((s, _) => NotesScript.WithEchoOff(s), all: true);

	internal static int UndoSecondsForTest = 20;

	// The registry is only read for this, and off this thread: a whole branch can be meant.
	internal void MakeUndo()
	{
		if (_shown?.Document is not { } d)
		{
			return;
		}
		string text = d.Text, when = DateTime.Now.ToString("g", CultureInfo.CurrentCulture);
		CancellationTokenSource stop = new CancellationTokenSource(TimeSpan.FromSeconds(UndoSecondsForTest));
		Task<NotesMade> work = Task.Run(() => NotesReg.Undo(text, when, stop.Token));
		if (!work.Wait(150))
		{
			Say("Reading the registry\u2026", 30.0);
		}
		Working = Later(work, m =>
		{
			stop.Dispose();
			if (m.Text == null)
			{
				Say(Sentence(m.Word!), 6.0);
				return;
			}
			Gives(m.Text, "Registry", m.Word);
		});
	}

	private void Other(Func<string, NotesMade> make, string language)
	{
		if (_shown?.Document is not { } d)
		{
			return;
		}
		// (a word that is selected, as after finding, does not mean: only from this line)
		string text = Part(_tab.Kind) is var (from, to) ? d.GetText(from, to - from) : d.Text;
		Working = Later(Task.Run(() => make(text)), m =>
		{
			if (m.Text == null)
			{
				Say(Sentence(m.Word!), 5.0);
				return;
			}
			Gives(m.Text, language, m.Word);
		});
	}

	private void Troubles() => Other(s => NotesShape.With(s, l => NotesKind.Level(l, out _, out _) > 0) is { Text: null } ? new NotesMade(null, "There are no errors or warnings in it.") : NotesShape.With(s, l => NotesKind.Level(l, out _, out _) > 0), "Log");

	// The lines something was found in, in a tab of their own.
	internal void OnlyLines()
	{
		if (_shown?.Document is not { } d || !Finds || _what!.Text.Length == 0)
		{
			return;
		}
		NotesQuery q = Query;
		string language = _tab.Kind;
		ITextSource text = d.CreateSnapshot();
		NotesEnding ending = _tab.Ending;
		Working = Later(Task.Run(delegate
		{
			string s = text.Text;
			NotesHits hits = q.Wrong != null ? NotesHits.None : q.All(s.Length, text.GetText, default);
			StringBuilder b = new StringBuilder();
			int done = -1, lines = 0;
			for (int i = 0; i < hits.Count; i++)
			{
				int at = hits.At[i];
				if (at < done)
				{
					continue;
				}
				int from = at == 0 ? 0 : s.LastIndexOfAny(LineEnds, at - 1) + 1, to = s.IndexOfAny(LineEnds, Math.Min(s.Length, at + hits.Length(i)));
				to = to < 0 ? s.Length : to;
				b.Append(s, from, to - from).Append('\n');
				(done, lines) = (to + 1, lines + 1);
			}
			return lines == 0 ? new NotesMade(null, "Not found.") : new NotesMade(b.ToString(), RegText.Many(lines, "line", "lines") + (hits.More ? ", and there are more." : "."));
		}), m =>
		{
			if (m.Text == null)
			{
				Say(m.Word!);
				return;
			}
			Gives(m.Text, language is "Log" or "CSV" ? language : "", m.Word, ending);
		});
	}

	private static readonly char[] LineEnds = { '\r', '\n' };

	// ----- for every text

	private void Counts()
	{
		if (_shown?.Document is not { } d)
		{
			return;
		}
		bool some = _shown.SelectionLength > 0;
		(int words, int letters, int full, int lines) = NotesShape.Count(some ? _shown.SelectedText : d.Text);
		Say((some ? "Selected: " : "") + RegText.Many(words, "word", "words") + ", " + RegText.Many(letters, "character", "characters") + ", " + full.ToString("N0", CultureInfo.CurrentCulture) + " without spaces, " + RegText.Many(lines, "line", "lines") + ".", 8.0);
	}

	// Of the bytes that are or would be in the file, so that it can be held against what others say of it.
	internal void Sum()
	{
		if (_shown?.Document is not { } d)
		{
			return;
		}
		bool some = _shown.SelectionLength > 0;
		string text = some ? _shown.SelectedText : "";
		ITextSource all = d.CreateSnapshot();
		(NotesCoding coding, byte[] tail) = (_tab.Coding, _tab.Tail);
		Working = Later(Task.Run(delegate
		{
			if (some)
			{
				return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
			}
			using MemoryStream m = new MemoryStream();
			using TextReader r = all.CreateReader();
			coding.Write(m, r, tail);
			m.Position = 0L;
			return Convert.ToHexStringLower(SHA256.HashData(m));
		}), sum => Tell((some ? "SHA-256 of the selection: " : "SHA-256 of the file: ") + sum, stays: true, ("Copy", "Copy it", () => Copied(sum))));
	}

	internal void Guid_()
	{
		string g = Guid.NewGuid().ToString();
		_shown?.Put(_tab.Kind == "Registry" ? "{" + g.ToUpperInvariant() + "}" : g);
	}

	// ----- the menu that goes with the text

	private string KindWord => _tab.Kind is { Length: > 0 } k ? NotesColours.Shown(k) : "Text";

	private object[] KindRows()
	{
		bool there = _shown?.Document != null, full = there && _tab.Length > 0;
		string kind = _tab.Kind, start = there ? Start(_shown!.Document) : "";
		MenuItem Do(string text, Func<string, NotesMade> act, bool lines = false, string keys = "") => Leaf(text, keys, () => Work((s, _) => act(s), lines), full);
		MenuItem tidy = Leaf(kind == "CSV" ? "Align the columns" : "Tidy", "Shift+Alt+F", () => Tidy(), full), check = Leaf("Check for mistakes", "F8", Check, full);
		List<object> rows = new List<object>();
		switch (kind)
		{
		case "Registry":
			rows.AddRange(new object[] { tidy, check });
			if (!NotesReg.HasHead(start))
			{
				rows.Add(Leaf("Add the first line", "", AddHead, full));
			}
			rows.AddRange(new object[] { Sep(), Leaf("Make an undo file", "", MakeUndo, full), Leaf("As reg commands", "", () => Other(NotesReg.ToBatch, "Batch"), full), Leaf("As PowerShell", "", () => Other(NotesReg.ToPowerShell, "PowerShell"), full) });
			break;
		case "Batch":
			rows.AddRange(new object[] { tidy, check });
			if (!NotesScript.HasEchoOff(start))
			{
				rows.Add(Leaf("Add @echo off", "", AddEchoOff, full));
			}
			rows.AddRange(new object[] { Sep(), Leaf("Its reg commands as a registry file", "", () => Other(NotesReg.FromBatch, "Registry"), full) });
			break;
		case "PowerShell":
			rows.AddRange(new object[] { tidy, check, Sep(), Leaf("Its registry commands as a registry file", "", () => Other(NotesReg.FromPowerShell, "Registry"), full) });
			break;
		case "Json":
			rows.AddRange(new object[] { tidy, Leaf("One line", "", () => Shape(NotesJson.Flat), full), Leaf("Sort the names", "", () => Shape(NotesJson.Sort), full) });
			if (there && NotesKind.Ending(kind, Start(_shown!.Document, NotesKind.Looks + 1)) == ".jsonl")
			{
				rows.Add(Leaf("Entries as one list", "", () => Shape(NotesJson.ToList), full));
			}
			rows.Add(check);
			break;
		case "XML":
			rows.AddRange(new object[] { tidy, Leaf("One line", "", () => Shape(NotesXml.Flat), full), check });
			break;
		case "CSV":
			char now = there ? NotesTable.Mark(start) : ',';
			MenuItem To(string name, char mark)
			{
				MenuItem i = TaskbarContextMenu.Choice(name, now == mark, () => Work((s, _) => NotesTable.Marked(s, mark), all: true));
				i.IsEnabled = full;
				return i;
			}
			rows.AddRange(new object[] { tidy, Leaf("Take the spaces out again", "", () => Shape(NotesTable.Tight), full), TaskbarContextMenu.Sub("Separator", To("Comma", ','), To("Semicolon", ';'), To("Tab", '\t'), To("Upright line", '|')), check });
			break;
		case "MarkDown":
			rows.AddRange(new object[] { Leaf("Bold", "Ctrl+B", () => _shown?.Around("**"), there), Leaf("Italic", "Ctrl+I", () => _shown?.Around("*"), there), Leaf("List", "Ctrl+Shift+8", () => _shown?.Listed(false), there), Leaf("Numbered list", "Ctrl+Shift+7", () => _shown?.Listed(true), there) });
			break;
		case "Log":
			rows.AddRange(new object[] { Leaf("Errors and warnings in a new tab", "", Troubles, full), Leaf("Only lines with\u2026", "", () => Find(false), full) });
			break;
		}
		if (kind.Length > 0 && NotesColours.CommentOf(_tab.Path, kind).Open.Length > 0 && kind != "Json")
		{
			rows.Insert(rows.Contains(check) ? rows.IndexOf(check) + 1 : rows.Count, Leaf("Comment", "Ctrl+/", Comment, there));
		}
		if (rows.Count > 0)
		{
			rows.Add(Sep());
		}
		rows.AddRange(new object[]
		{
			TaskbarContextMenu.Sub("Sort and clean up", Do("Sort, A to Z", s => NotesShape.Sort(s, false), true), Do("Sort, Z to A", s => NotesShape.Sort(s, true), true), Do("The other way round", NotesShape.Reverse, true), Sep(), Do("Remove doubled lines", NotesShape.Once, true), Do("Remove empty lines", NotesShape.Full, true), Do("Remove space at line ends", NotesShape.Trim, true), Sep(), Do("Join the lines", NotesShape.Join, true), Do("Number the lines", NotesShape.Number, true)),
			TaskbarContextMenu.Sub("Letters", Do("UPPER CASE", NotesShape.Upper), Do("lower case", NotesShape.Lower), Do("Title Case", NotesShape.Title)),
			TaskbarContextMenu.Sub("Encode", Do("Base64", s => NotesShape.To64(s, false)), Do("Base64 for PowerShell", s => NotesShape.To64(s, true)), Do("For a web address (%20)", NotesShape.ToUrl), Do("For JSON and C (\\n)", NotesShape.ToEscapes), Do("Decimal to hex", NotesShape.ToHex)),
			TaskbarContextMenu.Sub("Decode", Do("Base64", NotesShape.From64), Do("From a web address (%20)", NotesShape.FromUrl), Do("From JSON and C (\\n)", NotesShape.FromEscapes), Do("Hex to decimal", NotesShape.ToDecimal)),
			TaskbarContextMenu.Sub("Insert", Leaf("Time and date", "F5", Now, there), Leaf("New GUID", "", Guid_, there)),
			Leaf("Count words", "", Counts, there),
			Leaf("SHA-256", "", Sum, there),
			Sep(),
			TaskbarContextMenu.Check("Recognise pasted text", Knows, on => Keep("knows", on ? null : "0")),
			TaskbarContextMenu.Check("Tidy what I paste", Tidies, on => Keep("tidies", on ? "1" : null))
		});
		return rows.ToArray();
	}

	// By itself, none, or one of them.
	private object[] Languages()
	{
		NotesTab t = _tab;
		List<object> rows = new List<object>
		{
			TaskbarContextMenu.Choice("By itself", t.Language.Length == 0 || t.Known, delegate
			{
				Speaks(t, "");
				Recognise(t, quiet: true);
			}),
			TaskbarContextMenu.Choice("Plain text", t.Language == "-", () => Speaks(t, "-")),
			Sep()
		};
		rows.AddRange(NotesColours.Names.Select(n => (object)TaskbarContextMenu.Choice(NotesColours.Shown(n), t.Language == n || t.Known && t.Kind == n, () => Speaks(t, n))));
		return rows.ToArray();
	}

	// ----- what a value means, under the pointer

	private ToolTip? _hint;

	private void Hints(NotesTab t, NotesEditor e)
	{
		e.TextArea.TextView.MouseHover += delegate(object _, MouseEventArgs m)
		{
			if (t.Kind != "Registry" || t != _tab || e.Document == null)
			{
				return;
			}
			TextViewPosition? at = e.TextArea.TextView.GetPositionFloor(m.GetPosition(e.TextArea.TextView) + e.TextArea.TextView.ScrollOffset);
			if (at is { } p && Hint(e.Document, p.Line) is string word)
			{
				_hint ??= new ToolTip();
				(_hint.PlacementTarget, _hint.Placement, _hint.Content) = (e.TextArea.TextView, PlacementMode.Mouse, word);
				_hint.IsOpen = true;
			}
		};
		e.TextArea.TextView.MouseHoverStopped += delegate { EndHint(); };
	}

	private void EndHint()
	{
		if (_hint is { IsOpen: true })
		{
			_hint.IsOpen = false;
		}
	}

	// The whole value, whichever of its lines the pointer is on.
	internal static string? Hint(TextDocument d, int line)
	{
		DocumentLine a = d.GetLineByNumber(line), b = a;
		for (int n = 0; n < 400 && a.PreviousLine is { Length: > 0 } before && d.GetCharAt(before.EndOffset - 1) == '\\'; n++)
		{
			a = before;
		}
		for (int n = 0; n < 400 && b.Length > 0 && d.GetCharAt(b.EndOffset - 1) == '\\' && b.NextLine != null; n++)
		{
			b = b.NextLine;
		}
		return b.EndOffset - a.Offset is > 0 and < 60_000 ? NotesReg.Meaning(d.GetText(a.Offset, b.EndOffset - a.Offset)) : null;
	}

	// ----- saving for the first time

	private (string Name, string Filter) Named(NotesTab t)
	{
		string ending = "";
		if (t.Kind.Length > 0 && t.Editor?.Document is { } d)
		{
			ending = NotesKind.Ending(t.Kind, d.GetText(0, Math.Min(d.TextLength, NotesKind.Looks + 1)));
		}
		string name = string.Concat((t.Title.Length > 0 ? t.Title : "Untitled").Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim().TrimEnd('.');
		name = name.Length == 0 ? "Untitled" : name;
		const string usual = "Text files (*.txt)|*.txt|All files (*.*)|*.*";
		if (ending.Length == 0)
		{
			return (name + ".txt", usual);
		}
		string all = ending switch { ".bat" => "*.bat;*.cmd", ".yaml" => "*.yaml;*.yml", ".html" => "*.html;*.htm", ".js" => "*.js;*.ts", ".cpp" => "*.cpp;*.c;*.h", ".diff" => "*.diff;*.patch", _ => "*" + ending };
		return (name.EndsWith(ending, StringComparison.OrdinalIgnoreCase) ? name : name + ending, NotesKind.Words(t.Kind).Replace(" file", "") + " files (" + all + ")|" + all + "|" + usual);
	}

	// Two kinds of files have to be in an encoding of their own for Windows to read more than plain English letters in them. Only for
	// a note that is saved for the first time and whose encoding nobody has chosen.
	private static NotesCoding Fitting(NotesTab t, string path)
	{
		if (t.Path != null || t.Coded || t.Coding != NotesCoding.Utf8 || t.Editor?.Document is not { } d)
		{
			return t.Coding;
		}
		string kind = Path.GetExtension(path).ToLowerInvariant();
		if (kind is not (".reg" or ".ps1" or ".psm1") || Ascii.IsValid(d.Text))
		{
			return t.Coding;
		}
		return kind != ".reg" ? NotesCoding.Utf8Mark : Start(d, 200).TrimStart().StartsWith("REGEDIT4", StringComparison.OrdinalIgnoreCase) ? t.Coding : NotesCoding.Little;
	}
}
