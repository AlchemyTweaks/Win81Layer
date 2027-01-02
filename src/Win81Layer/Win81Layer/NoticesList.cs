#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// The list of what has come, by program, the newest first. Free cards on a Mac, a panel above the bar in Windows 11, a pane at the
// right edge in 8.1, a flyout of Aero in Windows 7. It is an ordinary window that has the keyboard, because the user asked for it, and
// nothing of it is left once it is closed.
internal sealed class NoticesList : Window, INoticesHome
{
	// What one card stands for: a notice, or all of one chat.
	private sealed class Entry
	{
		internal readonly List<Notice> All = new List<Notice>();   // the newest first

		internal string Key => All[0].Chat.Length > 0 ? All[0].Program + "|" + All[0].Chat : All[0].Id;

		internal int Stands => All.Sum(static n => Math.Max(1, n.Count));
	}

	private sealed class Group
	{
		internal required string Program, Name;

		internal ImageSource? Icon;

		internal readonly List<Entry> Entries = new List<Entry>();

		internal int Stands => Entries.Sum(static e => e.Stands);
	}

	private sealed class Row
	{
		internal required string Key;

		internal required FrameworkElement What;

		internal NoticesCard? Card;

		internal Entry? Entry;

		internal Group? Of;

		internal required Spring Y;

		internal double High, Fade = 1.0, FadeTo = 1.0;

		internal bool Leaves, Pile;
	}

	private readonly NoticesLook _l;

	private readonly NoticesSpot _spot;

	private readonly Canvas _all = new Canvas(), _rows = new Canvas();

	private readonly NoticesStack _view = new NoticesStack { ClipToBounds = true };

	private readonly NoticesDraws _back = new NoticesDraws(hit: true), _words = new NoticesDraws(), _bar = new NoticesDraws(hit: true), _footBack = new NoticesDraws(hit: true);

	private readonly TranslateTransform _shift = new TranslateTransform();

	private readonly List<Row> _lines = new List<Row>();

	private readonly HashSet<string> _open = new HashSet<string>();

	private readonly NoticesKey _clear, _quiet, _more, _undo, _end, _settings;

	private Group[] _groups = Array.Empty<Group>();

	private readonly Spring _in, _scroll = new Spring(0.0, 0.16, 1.0, 0.3), _tall = new Spring(0.0, 0.26, 1.0, 0.3);

	private double _extent, _viewTop, _viewHigh, _rest;

	private bool _closed, _going, _read, _menu;

	private ImageSource? _glass;

	private ImageBrush? _behind;

	private readonly double _pad, _cards, _headHigh, _w, _h;   // (_w, _h: the window; not Width and Height, which a screen of another scale changes for a moment)

	private static bool Tests => SettingsStore.ReadOnlyDiagnostics && !VmDiagnostics.Running;

	internal NoticesList(NoticesLook look, NoticesSpot spot)
	{
		(_l, _spot) = (look, spot);
		_pad = look.Kind switch { StyleKind.Mac => 0.0, StyleKind.Windows11 => 12.0, StyleKind.Windows81 => 20.0, _ => 13.0 };
		_cards = spot.Wide - 2.0 * _pad;
		_headHigh = look.Kind switch { StyleKind.Mac => 36.0, StyleKind.Windows11 => 48.0, StyleKind.Windows81 => 68.0, _ => 40.0 };
		Title = "Notifications";
		(WindowStyle, ResizeMode, AllowsTransparency, Background) = (WindowStyle.None, ResizeMode.NoResize, true, Brushes.Transparent);
		(ShowInTaskbar, Topmost, UseLayoutRounding, WindowStartupLocation, FocusVisualStyle) = (false, true, false, WindowStartupLocation.Manual, null);
		ShowActivated = !Tests;
		FontFamily = look.Face.FontFamily;
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		(Width, Height) = (_w, _h) = (spot.Px.Width / spot.Scale, spot.Px.Height / spot.Scale);
		(Left, Top) = Tests ? (-6000.0, -6000.0) : (spot.Px.Left / spot.Scale, spot.Px.Top / spot.Scale);
		_in = new Spring((spot.Wide + NoticesLook.Far + 14.0) * spot.Side, 0.32 * NoticesCard.Slow, 1.0) { Target = 0.0 };
		_clear = new NoticesKey(look, NoticesForm.Small, "Clear all", NoticesSign.None, "Clear all", () => ClearAll(), "Ctrl+Shift+Del");
		_quiet = new NoticesKey(look, NoticesForm.Sign, "", NoticesSign.Moon, "Do not disturb", () => Notices.Engine.SetQuiet(!Notices.Engine.Quiet.On));
		_more = new NoticesKey(look, NoticesForm.Sign, "", NoticesSign.More, "More", HeadMenu);
		_undo = new NoticesKey(look, NoticesForm.Small, "Undo", NoticesSign.None, "Undo", () => Notices.Engine.Undo(), "Ctrl+Z");
		_end = new NoticesKey(look, NoticesForm.Small, "End", NoticesSign.None, "End Do not disturb", () => Notices.Engine.SetQuiet(false));
		_settings = new NoticesKey(look, NoticesForm.Small, "Notification settings", NoticesSign.None, "Notification settings", () => { Away(); NoticesSurface.OpenPage("notifications"); });
		_all.RenderTransform = _shift;
		_all.Children.Add(_back);
		_all.Children.Add(_view);
		_view.Children.Add(_rows);
		_all.Children.Add(_bar);
		_all.Children.Add(_words);
		_all.Children.Add(_footBack);
		foreach (NoticesKey k in new[] { _clear, _quiet, _more, _undo, _end, _settings })
		{
			_all.Children.Add(k);
			k.Visibility = Visibility.Collapsed;
		}
		Canvas root = new Canvas { Width = _w, Height = _h, Children = { _all } };
		(_all.Width, _all.Height) = (_w, _h);
		Content = root;
		AutomationProperties.SetName(_view, "Notifications");
		_back.What.Add(Panel_);
		_bar.What.Add(Thumb);
		_bar.MouseLeftButtonDown += (_, e) => { e.Handled = true; if (BarDown(e.GetPosition(_bar).Y)) { _bar.CaptureMouse(); } };
		_bar.MouseMove += (_, e) => { if (_bar.IsMouseCaptured) { BarTo(e.GetPosition(_bar).Y); } };
		_bar.MouseLeftButtonUp += (_, e) => { e.Handled = true; _bar.ReleaseMouseCapture(); };
		SourceInitialized += delegate
		{
			nint h = new WindowInteropHelper(this).Handle;
			SetWindowLongPtrW(h, -20, GetWindowLongPtrW(h, -20) | 0x80);
			if (RenderOptions.ProcessRenderMode == RenderMode.Default && PresentationSource.FromVisual(this) is HwndSource { CompositionTarget: not null } source)
			{
				source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
			}
			if (!SettingsStore.FastSnapshot.NoticesInRecordings && !SetWindowDisplayAffinity(h, 0x11))
			{
				Logger.Log("Notices: list not kept out of recordings: " + Marshal.GetLastWin32Error());
			}
			if (!Tests)
			{
				NoticesPlaceOf.Keep(h, _spot.Px);
			}
		};
		Notices.Changed += Refresh;
		ShellTheme.Changed += Repainted;
		Closed += delegate
		{
			_closed = true;
			Notices.Changed -= Refresh;
			ShellTheme.Changed -= Repainted;
			Frames.Stop(Step);
			_undoEnds.Stop();
			_glass = null;
			if (!_going)
			{
				Notices.Engine.ListClosed();
			}
		};
		_undoEnds.Tick += delegate { _undoEnds.Stop(); Refresh(); };
	}

	// (as the column: exactly where it was meant to be, also when Windows makes it another size for a screen of another scale)
	protected override void OnDpiChanged(DpiScale before, DpiScale now)
	{
		base.OnDpiChanged(before, now);
		nint w = new WindowInteropHelper(this).Handle;
		Dispatcher.BeginInvoke(DispatcherPriority.Send, (Action)(() => NoticesPlaceOf.Keep(w, Tests ? NoticesPlaceOf.Qa(w, _spot.Px) : _spot.Px)));
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new LatePeer(this, _shown == 0 ? TimeSpan.Zero : System.Diagnostics.Stopwatch.GetElapsedTime(_shown));

	private long _shown;

	private nint _before;

	internal void Present()
	{
		if (!Tests)
		{
			_before = GetForegroundWindow();
		}
		Notices.Engine.ListOpened();
		if (_l.Glass || _l.Mac && GlassBack.On)
		{
			_glass = GlassBack.Behind(_spot.Px, _l.Body, pieces: true);
			_behind = _glass == null ? null : new ImageBrush(_glass) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0.0, 0.0, _w, _h), Stretch = Stretch.Fill };
		}
		_read = Notices.Engine.List.Count > 0 || Notices.Engine.State != NoticesState.Ours;
		Read();
		Build(first: true);
		_tall.Jump(_tall.Target);
		if (!Motion.Enabled)
		{
			_in.Jump(0.0);
		}
		else if (Motion.Mode == MotionMode.Reduced || _l.Aero || _l.Eleven)
		{
			// (the panels above the bar come as all flyouts do: a short way, and soft)
			_in.Jump(0.0);
			_all.Opacity = 0.0;
			_fade = 1.0;
			_rise = new Spring(_spot.Top ? -14.0 : 14.0, 0.26 * NoticesCard.Slow, 1.0) { Target = 0.0 };
		}
		Put();
		_shown = System.Diagnostics.Stopwatch.GetTimestamp();
		Show();
		if (!Tests)
		{
			nint w = new WindowInteropHelper(this).Handle;
			NoticesPlaceOf.Keep(w, _spot.Px);
			Activate();
			if (GetForegroundWindow() != w)
			{
				SetForegroundWindow(w);
			}
		}
		_all.Focusable = true;
		_all.FocusVisualStyle = null;
		_all.Focus();
		Move();
		if (!_read)
		{
			// (what Windows has is read at this moment; if nothing at all is said, there is nothing)
			DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400.0) };
			t.Tick += delegate
			{
				t.Stop();
				if (!_read && !_closed)
				{
					Refresh();
				}
			};
			t.Start();
		}
	}

	private double _fade = -1.0;

	private Spring? _rise;

	// It goes as quickly as it came; what was cleared is cleared for good.
	internal void Away()
	{
		if (_going || _closed)
		{
			return;
		}
		_going = true;
		Notices.Engine.ListClosed();
		nint back = _before, own = new WindowInteropHelper(this).Handle;
		if (!Tests && back != 0 && GetForegroundWindow() == own)
		{
			SetForegroundWindow(back);
		}
		IsHitTestVisible = false;
		if (!Motion.Enabled)
		{
			Dispatcher.BeginInvoke(Close);
			return;
		}
		if (Motion.Mode == MotionMode.Reduced || _l.Aero || _l.Eleven)
		{
			_fade = 0.0;
		}
		else
		{
			_in.Target = (_spot.Wide + NoticesLook.Far + 14.0) * _spot.Side;
			_leave = new Spring(_in.Value, 0.20 * NoticesCard.Slow, 1.0) { Speed = _in.Speed, Target = _in.Target };
		}
		Move();
	}

	private Spring? _leave;

	internal bool Left_ { get; private set; }   // closed because the user went elsewhere

	protected override void OnDeactivated(EventArgs e)
	{
		base.OnDeactivated(e);
		if (!_menu && !Tests && !_lines.Any(static r => r.Card is { HasMenu: true }))
		{
			Left_ = true;
			_before = 0;   // (the user went somewhere else: the keyboard is there already)
			Away();
		}
	}

	private void Repainted(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Away);   // (light became dark: the next one is made in the new colours)

	// --- what there is ----------------------------------------------------------------------------------------------------------------

	private readonly DispatcherTimer _undoEnds = new DispatcherTimer(DispatcherPriority.Background);

	private void Refresh()
	{
		if (_closed || _going)
		{
			return;
		}
		_read = true;
		Read();
		Build();
		Put();
		Move();
	}

	private void Read()
	{
		List<Group> groups = new List<Group>();
		Dictionary<string, Group> by = new Dictionary<string, Group>();
		Dictionary<string, Entry> chats = new Dictionary<string, Entry>();
		foreach (NoticeItem i in Notices.Engine.List)
		{
			Notice n = i.Notice;
			if (!by.TryGetValue(n.Program, out Group? g))
			{
				by[n.Program] = g = new Group { Program = n.Program, Name = NoticesWords.Clean(n.Name), Icon = n.Icon };
				groups.Add(g);
			}
			string chat = n.Chat.Length > 0 ? n.Program + "|" + n.Chat : "";
			if (chat.Length == 0 || !chats.TryGetValue(chat, out Entry? e))
			{
				e = new Entry();
				g.Entries.Add(e);
				if (chat.Length > 0)
				{
					chats[chat] = e;
				}
			}
			e.All.Add(n);
		}
		_groups = groups.ToArray();
		_open.RemoveWhere(p => !by.ContainsKey(p) || by[p].Entries.Count < 2);
		if (Notices.Engine.Cleared is { } cleared)
		{
			double ms = (cleared.Until - DateTimeOffset.Now).TotalMilliseconds;
			if (ms > 0.0 && !_undoEnds.IsEnabled)
			{
				_undoEnds.Interval = TimeSpan.FromMilliseconds(ms + 30.0);
				_undoEnds.Start();
			}
		}
		else
		{
			_undoEnds.Stop();
		}
	}

	private double Between => _l.Kind switch { StyleKind.Windows11 => 4.0, StyleKind.Windows81 => 8.0, StyleKind.Windows7 => 2.0, _ => _l.Gap };

	private double Apart => _l.Kind switch { StyleKind.Windows11 => 12.0, StyleKind.Windows81 => 16.0, StyleKind.Windows7 => 10.0, _ => 10.0 };

	// The rows that should be there, from what there is and what is unfolded. Rows that are there already move to their new place, new
	// ones come out of the pile they were under. Only as many as fill the view and one more view are made; the others when it is rolled.
	private void Build(bool first = false)
	{
		HashSet<string> wanted = new HashSet<string>();
		double y = 0.0, far = _scroll.Target + 2.0 * Math.Max(400.0, _spot.Tall);
		_rest = 0.0;
		int waiting = 0;
		foreach (Group g in _groups)
		{
			bool open = _open.Contains(g.Program), many = g.Entries.Count > 1;
			if (y > far)
			{
				waiting++;
				continue;
			}
			if (!_l.Mac || open && many)
			{
				Row h = Head(g, open && many, many, y, wanted, first);
				y += h.High;
			}
			double from = y;
			for (int i = 0; i < (open ? g.Entries.Count : 1); i++)
			{
				if (y > far)
				{
					_rest += (g.Entries.Count - i) * 82.0;
					break;
				}
				Entry e = g.Entries[i];
				Row r = Card(g, e, !open && many, y, i > 0 ? from : y, wanted, first);
				y += r.High + Between;
			}
			y += Apart - Between;
		}
		_rest += waiting * 90.0;
		_extent = Math.Max(0.0, y - Apart) + _rest;
		foreach (Row r in _lines)
		{
			if (!wanted.Contains(r.Key) && !r.Leaves)
			{
				r.Leaves = true;
				r.FadeTo = 0.0;
				r.What.IsHitTestVisible = false;
				if (r.Of != null && r.Card != null && !_open.Contains(r.Of.Program) && _lines.FirstOrDefault(o => o.Card != null && !o.Leaves && o.Of?.Program == r.Of.Program) is { } pile)
				{
					Aim(r.Y, pile.Y.Target);   // (folded: back under the first one)
					Panel.SetZIndex(r.What, -1);
				}
				else
				{
					r.Card?.Shrink();
				}
			}
		}
		if (!Motion.Enabled || first)
		{
			foreach (Row gone in _lines.Where(static r => r.Leaves).ToArray())
			{
				_lines.Remove(gone);
				_rows.Children.Remove(gone.What);
			}
		}
		_view.Says = "Notifications, " + _groups.Sum(static g => g.Stands);
	}

	private static void Aim(Spring s, double to)
	{
		if (Motion.Enabled)
		{
			s.Target = to;
		}
		else
		{
			s.Jump(to);
		}
	}

	private Row Card(Group g, Entry e, bool pile, double y, double from, HashSet<string> wanted, bool first)
	{
		string key = "c:" + e.Key;
		wanted.Add(key);
		Notice n = e.All[0];
		int under = pile ? Math.Min(2, g.Entries.Count - 1) : 0, stands = pile ? g.Stands : e.Stands;
		Row? r = _lines.FirstOrDefault(x => x.Key == key && !x.Leaves);
		if (r == null)
		{
			NoticesCard c = new NoticesCard(_l, this, n, _cards, true);
			c.Say(n, under, stands);
			c.Glass(_l.Mac ? _glass : null, new Rect(0.0, 0.0, _w, _h));
			r = new Row { Key = key, What = c, Card = c, Y = new Spring(first ? y : from, 0.28 * NoticesCard.Slow, 1.0) };
			if (!first && Motion.Enabled)
			{
				r.Fade = 0.0;
			}
			_rows.Children.Add(c);
			_lines.Add(r);
			c.QaSettle();
		}
		else if (r.Card!.N != n || r.Card.Under != under || r.Card.Stands != stands)
		{
			r.Card.Say(n, under, stands);
		}
		(r.Of, r.Entry, r.Pile, r.High) = (g, e, pile, r.Card.High);
		if (first)
		{
			r.Y.Jump(y);
		}
		else
		{
			Aim(r.Y, y);
		}
		return r;
	}

	private Row Head(Group g, bool open, bool many, double y, HashSet<string> wanted, bool first)
	{
		string key = "h:" + g.Program;
		wanted.Add(key);
		Row? r = _lines.FirstOrDefault(x => x.Key == key && !x.Leaves);
		if (r == null)
		{
			NoticesGroup h = new NoticesGroup(_l, _cards, g.Name, g.Icon, () => Fold(g.Program), () => ClearGroup(g.Program));
			if (_l.Mac)
			{
				h.Glass(_glass, new Rect(0.0, 0.0, _w, _h));
			}
			r = new Row { Key = key, What = h, Y = new Spring(y, 0.28 * NoticesCard.Slow, 1.0) };
			if (!first && Motion.Enabled)
			{
				r.Fade = 0.0;
			}
			_rows.Children.Add(h);
			_lines.Add(r);
		}
		((NoticesGroup)r.What).Say(many, open, g.Stands);
		(r.Of, r.High) = (g, ((NoticesGroup)r.What).High);
		if (first)
		{
			r.Y.Jump(y);
		}
		else
		{
			Aim(r.Y, y);
		}
		return r;
	}

	// --- places -----------------------------------------------------------------------------------------------------------------------

	private string _emptyWords = "", _emptySmall = "";

	private double PanelTop => _l.Mac || _l.Metro || _spot.Top ? _spot.End : _h - _spot.End - _tall.Value;

	// Head, view and foot, and how tall the panel has to be for what is in it.
	private void Put()
	{
		NoticesEngine e = Notices.Engine;
		NoticeQuiet quiet = e.Quiet;
		NoticesState state = e.State;
		NoticeCleared? cleared = e.Cleared is { } c && c.Until > DateTimeOffset.Now ? c : null;
		bool any = _groups.Length > 0, ours = state is NoticesState.Ours or NoticesState.Late;
		(_emptyWords, _emptySmall) = any || !_read ? ("", "") : ours ? ("No notifications", "") : state switch
		{
			NoticesState.OffInWindows => ("Notifications are off in Windows", "So there is nothing to show here."),
			NoticesState.Waiting => ("Windows shows them for a moment", "Ours come back by themselves."),
			NoticesState.Failed => ("Windows shows your notifications", "Ours could not start."),
			_ => ("Windows shows your notifications", "")
		};
		string line = QuietWords(quiet);
		double quietHigh = line.Length > 0 ? _l.Mac ? 36.0 + _l.Gap : 36.0 : 0.0, footHigh = cleared != null ? _l.Mac ? 36.0 : 40.0 : _l.Aero ? 36.0 : 0.0;
		double empty = _emptyWords.Length > 0 ? _emptySmall.Length > 0 || !ours ? 132.0 : 112.0 : !_read ? 112.0 : 0.0;
		double under = _l.Kind switch { StyleKind.Mac => _l.Gap, StyleKind.Windows81 => 0.0, _ => 0.0 }, foot = _l.Kind switch { StyleKind.Mac => 0.0, StyleKind.Windows11 => 12.0, StyleKind.Windows81 => 20.0, _ => 11.0 };
		double below = footHigh > 0.0 ? footHigh + (_l.Mac ? _l.Gap : _l.Aero ? AeroFrame : 0.0) : 0.0;   // (in Windows 7 the frame goes on under the foot)
		double need = _headHigh + under + quietHigh + Math.Max(_extent, empty) + (footHigh > 0.0 ? below : foot);
		double tall = _l.Metro ? _h - 2.0 * _spot.End : _l.Mac ? _spot.Tall : Math.Min(_spot.Tall, need);
		Aim(_tall, tall);
		if (_shown == 0)
		{
			_tall.Jump(tall);
		}
		_viewTop = _headHigh + under + quietHigh;
		_viewHigh = Math.Max(40.0, tall - _viewTop - (footHigh > 0.0 ? below : _l.Mac ? 0.0 : _l.Metro || _extent > tall - _viewTop - foot ? 1.0 : foot));
		_scroll.Target = Math.Clamp(_scroll.Target, 0.0, Math.Max(0.0, _extent - _viewHigh));
		_quietLine = line;
		_cleared = cleared;
		(_footHigh, _quietHigh) = (footHigh, quietHigh);
		_quiet.Names(quiet.On ? "Do not disturb is on" : "Do not disturb");
		_quiet.Visibility = ours ? Visibility.Visible : Visibility.Collapsed;
		_more.Visibility = Visibility.Visible;
		_clear.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
		_undo.Visibility = cleared != null ? Visibility.Visible : Visibility.Collapsed;
		_end.Visibility = line.Length > 0 && quiet.Why is NoticeHold.Quiet or NoticeHold.Hours or NoticeHold.Mode && line.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		_settings.Visibility = _l.Aero && cleared == null || _emptyWords.Length > 0 && !ours ? Visibility.Visible : Visibility.Collapsed;
		Draw();
		Follow();
	}

	private const double AeroFrame = 5.0;

	private string _quietLine = "";

	private NoticeCleared? _cleared;

	private double _footHigh, _quietHigh;

	internal static string QuietWords(NoticeQuiet q)
	{
		string until = q.Until is { } u ? " until " + (u.LocalDateTime.Date > DateTime.Now.Date.AddDays(1.0) ? u.LocalDateTime.ToString("ddd ", System.Globalization.CultureInfo.GetCultureInfo("en-GB")) : "") + NoticesTime.Clock(u) : "";
		return q.Why switch
		{
			NoticeHold.Quiet => "Do not disturb is on" + until,
			NoticeHold.Hours => "Quiet hours" + until,
			NoticeHold.Mode => (q.Mode.Length > 0 ? q.Mode : "A mode") + " is on" + until,
			NoticeHold.WindowsQuiet => "Do not disturb is on in Windows",
			NoticeHold.Game => "Quiet while you play",
			NoticeHold.Full => "Quiet while a window fills the screen",
			NoticeHold.Presenting => "Quiet while you present",
			NoticeHold.Recording => "Quiet while you record",
			_ => ""
		};
	}

	private double TextLeft => _l.Kind switch { StyleKind.Mac => 16.0, StyleKind.Windows11 => 16.0, StyleKind.Windows81 => 20.0, _ => 15.0 };

	private double TextRight => _l.Kind switch { StyleKind.Mac => 8.0, StyleKind.Windows11 => 12.0, StyleKind.Windows81 => 16.0, _ => 12.0 };

	// The still parts: words of head, quiet line, empty list and foot.
	private void Draw()
	{
		double w = _spot.Wide, left = _spot.Left;
		_words.What.Clear();
		_footBack.What.Clear();
		(_words.Width, _words.Height) = (_w, _h);
		double top = 0.0;
		OneLine title = _l.Metro ? new OneLine("Notifications", _l.Light, 20.0, _l.Ink, 1.0) : new OneLine("Notifications", _l.Strong, _l.Eleven ? 14.0 : 13.0, _l.TitleInk, 1.0);
		double titleY = _l.Metro ? 20.0 : 0.0, titleHigh = _l.Metro ? 28.0 : _l.Aero ? _headHigh + 2.0 : _headHigh;
		_words.What.Add(dc => title.Draw(dc, left + TextLeft, top + titleY + Math.Round((titleHigh - title.Height) / 2.0)));
		if (_quietLine.Length > 0)
		{
			double y = _headHigh + (_l.Mac ? _l.Gap : 0.0);
			OneLine q = new OneLine(_quietLine, _l.Face, _l.Aero ? 12.0 : 13.0, _l.Ink, 1.0, w - TextLeft - 24.0 - TextRight - 60.0);
			_words.What.Add(dc =>
			{
				if (!_l.Mac)
				{
					dc.DrawRoundedRectangle(_l.High ? _l.Plate : _l.Lifted, null, new Rect(left + _pad, y, w - 2.0 * _pad, 32.0), _l.Inner, _l.Inner);
				}
				double x = _l.Mac ? left + TextLeft : left + _pad + 10.0;
				NoticesSigns.Draw(dc, NoticesSign.Moon, new Point(x + 6.0, y + (_l.Mac ? 18.0 : 16.0)), _l.Ink2);
				q.Draw(dc, x + 20.0, y + Math.Round(((_l.Mac ? 36.0 : 32.0) - q.Height) / 2.0));
			});
		}
		if (_emptyWords.Length > 0)
		{
			double y = _viewTop, high = _l.Mac ? 104.0 : _l.Metro ? 132.0 : Math.Max(100.0, _viewHigh), mid = left + w / 2.0;
			OneLine first = new OneLine(_emptyWords, _l.Face, _l.Aero ? 12.0 : 13.0, _l.Ink, 1.0, w - 40.0);
			OneLine? second = _emptySmall.Length > 0 ? new OneLine(_emptySmall, _l.Face, 12.0, _l.Ink2, 1.0, w - 40.0) : null;
			double block = 26.0 + 10.0 + 18.0 + (second != null ? 18.0 : 0.0) + (_settings.Visibility == Visibility.Visible && !_l.Aero ? 36.0 : 0.0), from = y + Math.Round((high - block) / 2.0);
			_words.What.Add(dc =>
			{
				NoticesSigns.Draw(dc, NoticesSign.Bell, new Point(mid, from + 12.0), _l.Ink2, 1.7);
				first.Draw(dc, mid - first.Width / 2.0, from + 36.0);
				second?.Draw(dc, mid - second.Width / 2.0, from + 54.0);
			});
			_emptyKey = from + 36.0 + 18.0 + (second != null ? 18.0 : 0.0) + 10.0;
			_emptyHigh = high;
		}
		if (_cleared != null)
		{
			string said = _cleared.Count == 1 ? "1 cleared" : _cleared.Count + " cleared";
			OneLine f = new OneLine(said, _l.Face, _l.Aero ? 12.0 : 13.0, _l.Ink, 1.0);
			double high = _l.Mac ? 36.0 : 40.0;
			_footBack.What.Add(dc =>
			{
				if (!_l.Mac)
				{
					dc.DrawRectangle(_l.Line, null, new Rect(_l.Aero ? 6.0 : 0.0, 0.0, w - (_l.Aero ? 12.0 : 0.0), 1.0));
				}
				f.Draw(dc, TextLeft, Math.Round((high - f.Height) / 2.0));
			});
		}
		else if (_l.Aero)
		{
			_footBack.What.Add(dc => dc.DrawRectangle(_l.Line, null, new Rect(6.0, 0.0, w - 12.0, 1.0)));
		}
		_words.InvalidateVisual();
		_footBack.InvalidateVisual();
	}

	private double _emptyKey, _emptyHigh;

	// What follows the height of the panel and the rolling of the list: every picture of a movement.
	private void Follow()
	{
		double top = Math.Round(PanelTop), left = _spot.Left, w = _spot.Wide, tall = _tall.Value;
		_back.Width = _w;
		_back.Height = _h;
		_back.InvalidateVisual();
		Canvas.SetTop(_words, top);
		void At(NoticesKey k, double right, double y, double high, out double next)
		{
			if (k.Visibility != Visibility.Visible)
			{
				next = right;
				return;
			}
			(k.Width, k.Height) = (k.Want, k.High);
			Canvas.SetLeft(k, right - k.Width);
			Canvas.SetTop(k, y + Math.Round((high - k.High) / 2.0));
			next = right - k.Width - (k == _clear ? 6.0 : 2.0);
		}
		double headTop = _l.Metro ? top + 20.0 : top, headHigh = _l.Metro ? 28.0 : _l.Aero ? _headHigh + 2.0 : _headHigh;
		At(_more, left + w - (_l.Mac ? 8.0 : TextRight), headTop, headHigh, out double x);
		At(_quiet, x, headTop, headHigh, out x);
		At(_clear, x - 4.0, headTop, headHigh, out x);
		double quietTop = top + _headHigh + (_l.Mac ? _l.Gap : 0.0);
		At(_end, left + w - (_l.Mac ? 8.0 : _pad + 6.0), quietTop, _l.Mac ? 36.0 : 32.0, out _);
		double footTop = top + tall - _footHigh - (_l.Aero ? AeroFrame : 0.0);
		Canvas.SetLeft(_footBack, left);
		Canvas.SetTop(_footBack, footTop);
		(_footBack.Width, _footBack.Height) = (w, _footHigh);
		At(_undo, left + w - (_l.Mac ? 8.0 : TextRight), footTop, _footHigh, out _);
		if (_settings.Visibility == Visibility.Visible)
		{
			(_settings.Width, _settings.Height) = (_settings.Want, _settings.High);
			Canvas.SetLeft(_settings, Math.Round(left + (_l.Aero ? 12.0 : (w - _settings.Width) / 2.0)));
			Canvas.SetTop(_settings, _l.Aero ? footTop + Math.Round((_footHigh - _settings.Height) / 2.0) : top + _emptyKey);
		}
		// the view: on a Mac with room for the shadows and the x of its cards
		double beyond = _l.Mac ? NoticesSpot.Room : 0.0, over = _l.Mac ? 12.0 : 0.0;
		Canvas.SetLeft(_view, left + _pad - beyond);
		Canvas.SetTop(_view, top + _viewTop - over);
		_view.Width = _cards + beyond + (_l.Mac ? Math.Min(14.0, _w - left - w) : 0.0);
		_view.Height = Math.Max(0.0, _viewHigh + over - Math.Max(0.0, _tall.Target - tall) + (_l.Mac ? Math.Min(NoticesLook.Far, _footHigh > 0.0 ? _l.Gap : NoticesLook.Far) : 0.0));
		Canvas.SetLeft(_bar, left + BarLeft - 4.0);
		Canvas.SetTop(_bar, top + _viewTop);
		(_bar.Width, _bar.Height) = (12.0, _viewHigh);
		_bar.InvalidateVisual();
		if (_l.Mac)
		{
			Soften(over);
		}
		foreach (Row r in _lines)
		{
			Position(r, left + _pad - beyond, top + _viewTop - over, beyond, over);
		}
	}

	private (double Top, double Foot, double High) _soft;

	// On a Mac the cards lie free: where the list goes on they fade out before they meet the head or the foot.
	private void Soften(double over)
	{
		double max = Math.Max(0.0, _extent - _viewHigh), from = Math.Clamp(_scroll.Value / 12.0, 0.0, 1.0), to = Math.Clamp((max - _scroll.Value) / 12.0, 0.0, 1.0), high = Math.Round(_view.Height);
		(double, double, double) now = (Math.Round(from, 1), Math.Round(to, 1), high);
		if (now == _soft && _view.OpacityMask != null || high < 80.0)
		{
			return;
		}
		_soft = now;
		if (now.Item1 == 0.0 && now.Item2 == 0.0)
		{
			_view.OpacityMask = null;
			return;
		}
		LinearGradientBrush b = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0.0, 0.0), EndPoint = new Point(0.0, high) };
		void Stop(double y, double clear) => b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(255.0 * (1.0 - clear)), 0, 0, 0), Math.Clamp(y / high, 0.0, 1.0)));
		Stop(over - 8.0, now.Item1);
		Stop(over + 10.0, 0.0);
		Stop(high - 26.0, 0.0);
		Stop(high - 6.0, now.Item2);
		b.Freeze();
		_view.OpacityMask = b;
	}

	private void Position(Row r, double right, double down, double beyond, double over)
	{
		double y = _spot.Snap(r.Y.Value - _scroll.Value + over);
		r.What.Opacity = Math.Clamp(r.Fade, 0.0, 1.0);
		if (r.Card != null)
		{
			r.Card.At(beyond, y, right, down);
		}
		else
		{
			((NoticesGroup)r.What).At(beyond, y, right, down);
		}
		// what is rolled out of sight is not drawn
		bool seen = y + r.High + 20.0 > 0.0 && y < _view.Height + 20.0;
		r.What.Visibility = seen ? Visibility.Visible : Visibility.Hidden;
	}

	// --- drawing ------------------------------------------------------------------------------------------------------------------------

	private void Panel_(DrawingContext dc)
	{
		double top = Math.Round(PanelTop), tall = _tall.Value, left = _spot.Left, w = _spot.Wide;
		if (_l.Mac)
		{
			// no panel: head, quiet line, and foot are cards like the others
			_l.Back(dc, new Rect(left, top, w, _headHigh), _behind, null, 0, false, 18.0);
			if (_quietLine.Length > 0)
			{
				_l.Back(dc, new Rect(left, top + _headHigh + _l.Gap, w, 36.0), _behind, null, 0, false, 18.0);
			}
			if (_emptyWords.Length > 0)
			{
				_l.Back(dc, new Rect(left, top + _viewTop, w, _emptyHigh), _behind, null, 0, false);
			}
			if (_cleared != null)
			{
				_l.Back(dc, new Rect(left, top + tall - 36.0, w, 36.0), _behind, null, 0, false, 18.0);
			}
			return;
		}
		if (_l.Metro)
		{
			dc.DrawRectangle(_l.Body, null, new Rect(left, top, w, _h - 2.0 * top));
			dc.DrawRectangle(_l.High ? _l.Ink : _l.Line, null, new Rect(left, top, 1.0, _h - 2.0 * top));
			return;
		}
		_l.Back(dc, new Rect(left, top, w, tall), _behind, null, 0, false);
	}

	private double BarLeft => _spot.Wide + (_l.Mac ? 5.0 : _l.Eleven ? -7.0 : -11.0);

	// Where the thumb is, and how high; none when everything fits.
	private (double At, double High)? Grip
	{
		get
		{
			if (_extent <= _viewHigh + 1.0 || _viewHigh < 60.0)
			{
				return null;
			}
			double high = Math.Max(28.0, _viewHigh * _viewHigh / _extent);
			return ((_viewHigh - high) * Math.Clamp(_scroll.Value / Math.Max(1.0, _extent - _viewHigh), 0.0, 1.0), high);
		}
	}

	private void Thumb(DrawingContext dc)
	{
		if (Grip is not (double at, double high))
		{
			return;
		}
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, 12.0, _viewHigh));   // (wider than what is seen, for the hand)
		dc.DrawRoundedRectangle(_l.Mac && !_l.High ? MacThumb : _l.High ? _l.Ink : _l.PlateOver, null, new Rect(4.0, at, _l.Mac || _l.Eleven ? 4.0 : 5.0, high), _l.Metro ? 0.0 : 2.0, _l.Metro ? 0.0 : 2.0);
	}

	private double _gripAt;   // where the hand has the thumb

	// On the thumb: it goes with the hand (true). Beside it: one page.
	internal bool BarDown(double y)
	{
		if (Grip is not (double at, double high))
		{
			return false;
		}
		if (y < at || y > at + high)
		{
			Roll(_scroll.Target + (y < at ? -Page : Page));
			return false;
		}
		_gripAt = y - at;
		_scroll.Jump(_scroll.Value);
		return true;
	}

	internal void BarTo(double y)
	{
		if (Grip is (_, double high))
		{
			_scroll.Jump(Math.Clamp((y - _gripAt) / Math.Max(1.0, _viewHigh - high), 0.0, 1.0) * Math.Max(0.0, _extent - _viewHigh));
			Roll(_scroll.Value);
		}
	}

	private double Page => Math.Max(40.0, _viewHigh - 40.0);

	private static readonly Brush MacThumb = NoticesLook.Solid(Color.FromArgb(0x8C, 0x9A, 0x94, 0x8C));

	// --- movement ------------------------------------------------------------------------------------------------------------------------

	public void Move()
	{
		if (!_closed)
		{
			Frames.Run(Step);
		}
	}

	private bool Step(double dt)
	{
		if (_closed)
		{
			return false;
		}
		bool more = false, rolls = _scroll.Step(dt) | _tall.Step(dt);
		more |= rolls;
		Spring side = _leave ?? _in;
		more |= side.Step(dt);
		_shift.X = side.Value;
		if (_rise != null)
		{
			more |= _rise.Step(dt);
			_shift.Y = _rise.Value;
		}
		if (_fade >= 0.0 && _all.Opacity != _fade)
		{
			_all.Opacity = _fade > _all.Opacity ? Math.Min(_fade, _all.Opacity + dt / 0.12) : Math.Max(_fade, _all.Opacity - dt / 0.10);
			more |= _all.Opacity != _fade;
		}
		foreach (Row r in _lines.ToArray())
		{
			bool moves = r.Y.Step(dt) | (r.Card?.Step(dt) ?? false);
			if (r.Fade != r.FadeTo)
			{
				r.Fade = r.Fade < r.FadeTo ? Math.Min(r.FadeTo, r.Fade + dt / 0.12) : Math.Max(r.FadeTo, r.Fade - dt / 0.10);
				moves |= r.Fade != r.FadeTo;
			}
			if (r.Leaves && r.Fade <= 0.0)
			{
				_lines.Remove(r);
				_rows.Children.Remove(r.What);
				rolls = true;
				continue;
			}
			more |= moves;
			rolls |= moves;
		}
		if (rolls)
		{
			Follow();
		}
		if (_going && (_leave is { Resting: true } || _fade == 0.0 && _all.Opacity == 0.0))
		{
			Dispatcher.BeginInvoke(Close);
			return false;
		}
		return more;
	}

	private void Roll(double to)
	{
		to = Math.Clamp(to, 0.0, Math.Max(0.0, _extent - _viewHigh));
		bool more = _rest > 0.0 && to + 2.0 * Math.Max(400.0, _spot.Tall) > _extent - _rest;
		Aim(_scroll, to);
		if (more)
		{
			Build();
			Put();
		}
		Follow();
		Move();
	}

	protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
	{
		base.OnPreviewMouseWheel(e);
		e.Handled = true;
		Roll(_scroll.Target - e.Delta * 0.8);
	}

	private double _touchY = double.NaN, _touchScroll;

	protected override void OnPreviewTouchDown(TouchEventArgs e)
	{
		base.OnPreviewTouchDown(e);
		(_touchY, _touchScroll) = (e.GetTouchPoint(this).Position.Y, _scroll.Value);
	}

	protected override void OnPreviewTouchMove(TouchEventArgs e)
	{
		base.OnPreviewTouchMove(e);
		double by = e.GetTouchPoint(this).Position.Y - _touchY;
		if (!double.IsNaN(_touchY) && Math.Abs(by) > 10.0)
		{
			_rolled = true;
			_scroll.Jump(Math.Clamp(_touchScroll - by, 0.0, Math.Max(0.0, _extent - _viewHigh)));
			Roll(_scroll.Value);
		}
	}

	protected override void OnPreviewTouchUp(TouchEventArgs e)
	{
		base.OnPreviewTouchUp(e);
		_touchY = double.NaN;
		Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate { _rolled = false; });
	}

	private bool _rolled;   // (a finger that rolled the list has not clicked a card)

	// --- what is done -----------------------------------------------------------------------------------------------------------------------

	private Row? Of(NoticesCard c) => _lines.FirstOrDefault(r => r.Card == c && !r.Leaves);

	internal void Fold(string program)
	{
		if (!_open.Remove(program))
		{
			_open.Add(program);
		}
		Build();
		Put();
		Move();
	}

	public void Click(NoticesCard c)
	{
		if (_rolled || Of(c) is not Row r)
		{
			return;
		}
		if (r.Pile)
		{
			Fold(r.Of!.Program);
			return;
		}
		c.Do(-1);
	}

	// The engine has taken it out of the list and says so itself; the keyboard goes with the program that came forward.
	public void Done(NoticesCard c) => Refresh();

	public void Clear(NoticesCard c)
	{
		if (Of(c) is Row r)
		{
			Step_(r);
			Clear(r.Pile ? r.Of!.Entries.SelectMany(static e => e.All) : r.Entry!.All);
		}
	}

	private void Clear(IEnumerable<Notice> which)
	{
		Notice[] all = which.ToArray();
		foreach (Notice n in all)
		{
			NoticesDrafts.Drop(n);
		}
		Notices.Engine.Clear(all.Select(static n => n.Id).ToArray());
		Said();
	}

	private void ClearGroup(string program)
	{
		if (_groups.FirstOrDefault(g => g.Program == program) is Group g)
		{
			Clear(g.Entries.SelectMany(static e => e.All));
		}
	}

	private void ClearAll()
	{
		if (_groups.Length > 0)
		{
			foreach (Notice n in _groups.SelectMany(static g => g.Entries).SelectMany(static e => e.All))
			{
				NoticesDrafts.Drop(n);
			}
			Notices.Engine.Clear(null);
			Said();
		}
	}

	private void Said() => NoticesSay.Out(_view, (Notices.Engine.Cleared?.Count ?? 0) + " cleared. Undo with Control Z.", "cleared");

	public void PutAway(NoticesCard c) => Refresh();

	public void Grown(NoticesCard c)
	{
		if (Of(c) != null)
		{
			Build();
			Put();
			Move();
		}
	}

	public void Write(NoticesCard c)
	{
	}

	public void LeftField(NoticesCard c)
	{
	}

	public void Grab(NoticesCard c, bool on)
	{
	}

	public bool Points => true;

	public void Hold(NoticesCard c, bool on)
	{
		if (!on && !Tests && !_going && !IsActive && !_lines.Any(static r => r.Card is { HasMenu: true }))
		{
			Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				if (!IsActive && !_closed && !_going)
				{
					Away();   // (a menu was open, and the click that closed it went to another window)
				}
			});
		}
	}

	public void ShowList()
	{
	}

	public bool Press(NoticesCard c) => Of(c) != null;

	public bool Drag(NoticesCard c, double by, double speed, bool end) => false;

	// --- the menu of the head ------------------------------------------------------------------------------------------------------------------

	internal ContextMenu? QaMenu;

	private void HeadMenu()
	{
		NoticesEngine e = Notices.Engine;
		DateTimeOffset now = DateTimeOffset.Now;
		List<object> rows = new List<object>();
		if (e.State is NoticesState.Ours or NoticesState.Late)
		{
			rows.Add(TaskbarContextMenu.Sub("Do not disturb",
				TaskbarContextMenu.Choice("Off", !e.Quiet.On, () => e.SetQuiet(false)),
				TaskbarContextMenu.Choice("For an hour", false, () => e.SetQuiet(true, now.AddHours(1.0))),
				TaskbarContextMenu.Choice("Until tomorrow", false, () => e.SetQuiet(true, NoticesTime.At(now, 1, 8))),
				TaskbarContextMenu.Choice("Until I turn it off", e.Quiet is { Why: NoticeHold.Quiet, Until: null }, () => e.SetQuiet(true))));
			IReadOnlyList<NoticeMuted> muted = e.Muted;
			if (muted.Count > 0)
			{
				rows.Add(TaskbarContextMenu.Sub("Muted now", muted.Select(m => (object)TaskbarContextMenu.Leaf("Turn on: " + NoticesMenu.Safe(m.Words.Length > 0 ? NoticesWords.Clean(m.Words) : m.Program), () => e.Unmute(m.Key))).ToArray()));
			}
			rows.Add(TaskbarContextMenu.Sep());
		}
		rows.Add(TaskbarContextMenu.Leaf("Notification settings...", () => { Away(); NoticesSurface.OpenPage("notifications"); }));
		if (e.State is NoticesState.Ours or NoticesState.Late or NoticesState.Waiting)
		{
			// (the way back, two clicks from the clock)
			rows.Add(TaskbarContextMenu.Leaf("Let Windows show them", delegate
			{
				_ = e.UseOurs(false);
				Away();
			}));
		}
		ContextMenu m = NoticesMenu.Make(rows);
		(m.PlacementTarget, m.Placement, m.VerticalOffset) = (_more, System.Windows.Controls.Primitives.PlacementMode.Bottom, 4.0);
		_menu = true;
		m.Closed += delegate
		{
			_menu = false;
			Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				if (!IsActive && !_closed && !_going && !Tests)
				{
					Away();
				}
			});
		};
		QaMenu = m;
		if (!Tests)
		{
			m.IsOpen = true;
		}
	}

	// --- keyboard ---------------------------------------------------------------------------------------------------------------------------------

	private NoticesCard? _at;

	internal NoticesCard? QaAt => _at;

	private Row[] Cards => _lines.Where(static r => r.Card != null && !r.Leaves).OrderBy(static r => r.Y.Target).ToArray();

	private void Go(Row r)
	{
		if (_at != null && _at != r.Card)
		{
			_at.ShowRing(false);
			if (!_at.IsMouseOver)
			{
				_at.Look_(false);
			}
		}
		_at = r.Card;
		r.Card!.Focus();
		r.Card.Look_(true);
		r.Card.ShowRing(true);
		double top = r.Y.Target, foot = top + r.High;
		if (top < _scroll.Target)
		{
			Roll(top - (r.Of != null && !_l.Mac ? 28.0 : 0.0));
		}
		else if (foot > _scroll.Target + _viewHigh)
		{
			Roll(foot - _viewHigh);
		}
	}

	// The keyboard moves on before the card it is on goes.
	private void Step_(Row r)
	{
		if (_at == r.Card)
		{
			Row[] all = Cards;
			int i = Array.IndexOf(all, r);
			if (all.Length > 1)
			{
				Go(all[i + 1 < all.Length ? i + 1 : i - 1]);
			}
			else
			{
				_at = null;
				_all.Focus();
			}
		}
	}

	protected override void OnPreviewKeyDown(KeyEventArgs e)
	{
		base.OnPreviewKeyDown(e);
		if (!e.Handled && e.Key is Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown && e.OriginalSource is not TextBox)
		{
			e.Handled = Key_(e.Key, Keyboard.Modifiers, true);
		}
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		if (!e.Handled && e.OriginalSource is not TextBox)
		{
			e.Handled = Key_(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers, e.OriginalSource is not NoticesKey);
		}
	}

	internal bool Key_(Key key, ModifierKeys with, bool onCard)
	{
		Row[] all = Cards;
		Row? now = _at == null ? null : all.FirstOrDefault(r => r.Card == _at);
		int i = now == null ? -1 : Array.IndexOf(all, now);
		switch (key)
		{
		case Key.Escape:
			Away();
			return true;
		case Key.Down when with == 0 && all.Length > 0:
			Go(all[Math.Min(all.Length - 1, i + 1)]);
			return true;
		case Key.Up when with == 0 && all.Length > 0:
			Go(all[Math.Max(0, i - 1)]);
			return true;
		case Key.Home when all.Length > 0:
			Roll(0.0);
			Go(all[0]);
			return true;
		case Key.End when all.Length > 0:
			while (_rest > 0.0)
			{
				_scroll.Target += 4000.0;   // (now all of them are needed)
				Build();
			}
			Put();
			Go(Cards[^1]);
			return true;
		case Key.PageDown or Key.PageUp when with == 0 && all.Length > 0:
		{
			// (the choice goes as far as the list does, and at least to the next one)
			bool on = key == Key.PageDown;
			double from = now?.Y.Target ?? _scroll.Target, to = from + (on ? Page : -Page);
			Roll(_scroll.Target + (on ? Page : -Page));
			all = Cards;
			int at = on ? Array.FindLastIndex(all, r => r.Y.Target + r.High <= to + 40.0) : Array.FindIndex(all, r => r.Y.Target >= to);
			i = now == null ? -1 : Array.IndexOf(all, now);
			Go(all[on ? Math.Min(all.Length - 1, Math.Max(at, i + 1)) : Math.Max(0, i < 0 ? at : Math.Min(at < 0 ? i : at, i - 1))]);
			return true;
		}
		case Key.Z when with == ModifierKeys.Control:
			Notices.Engine.Undo();
			return true;
		case Key.Delete when with == (ModifierKeys.Control | ModifierKeys.Shift):
			ClearAll();
			return true;
		case Key.Delete when with == ModifierKeys.Control && now != null:
			ClearGroup(now.Of!.Program);
			return true;
		case Key.Right when with == 0 && now is { Pile: true }:
		case Key.Space when with == 0 && now is { Pile: true } && onCard:
			Fold(now.Of!.Program);
			return true;
		case Key.Left when with == 0 && now != null && _open.Contains(now.Of!.Program):
			Row first = all.First(r => r.Of == now.Of);
			Fold(now.Of.Program);
			Go(first);
			return true;
		}
		return now != null && (onCard || key is not (Key.Enter or Key.Space)) && now.Card!.Key_(key, with);
	}

	// --- diagnostics -------------------------------------------------------------------------------------------------------------------------------

	internal NoticesCard[] QaCards => Cards.Select(static r => r.Card!).ToArray();

	internal int QaMade => _lines.Count;

	internal string QaEmpty => _emptyWords;

	internal string QaQuiet => _quietLine;

	internal int QaCleared => _cleared?.Count ?? 0;

	internal double QaExtent => _extent;

	internal double QaScroll => _scroll.Target;

	internal (double At, double High)? QaGrip => Grip;

	internal (double Top, double High, double Foot) QaView => (_viewTop, _viewHigh, _footHigh > 0.0 ? Canvas.GetTop(_footBack) - Math.Round(PanelTop) : double.PositiveInfinity);

	internal IEnumerable<NoticesKey> QaKeys => new[] { _clear, _quiet, _more, _undo, _end, _settings }.Where(static k => k.Visibility == Visibility.Visible);

	internal void QaMenuOfHead() => HeadMenu();

	internal void QaSettle()
	{
		for (int i = 0; i < 200 && Step(0.04); i++)
		{
		}
		Follow();
	}

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern bool SetForegroundWindow(nint w);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool SetWindowDisplayAffinity(nint w, uint affinity);

	[DllImport("user32.dll")]
	private static extern nint GetWindowLongPtrW(nint window, int index);

	[DllImport("user32.dll")]
	private static extern nint SetWindowLongPtrW(nint window, int index, nint value);
}

// The line above the cards of one program: whose they are, folding them, clearing them.
internal sealed class NoticesGroup : Canvas
{
	private readonly NoticesLook _l;

	private readonly double _wide;

	private readonly string _name;

	private readonly ImageSource? _icon;

	private readonly NoticesDraws _draws = new NoticesDraws(hit: true);

	private readonly NoticesKey _fold, _clear;

	private readonly Action _folds;

	private readonly TranslateTransform _place = new TranslateTransform(), _behind = new TranslateTransform();

	private ImageBrush? _glass;

	private bool _many, _open;

	private int _stands;

	internal double High => _l.Mac ? 36.0 + _l.Gap : 28.0;

	internal NoticesGroup(NoticesLook l, double wide, string name, ImageSource? icon, Action fold, Action clear)
	{
		(_l, _wide, _name, _icon, _folds) = (l, wide, name, icon, fold);
		(Width, Height, RenderTransform) = (wide, High, _place);
		_draws.What.Add(Draw);
		(_draws.Width, _draws.Height) = (wide, l.Mac ? 36.0 : 28.0);
		Children.Add(_draws);
		_fold = new NoticesKey(l, NoticesForm.Small, "Show less", NoticesSign.None, "Show less of " + name, fold, "Left");
		_clear = new NoticesKey(l, NoticesForm.Sign, "", NoticesSign.Close, "Clear all of " + name, clear, "Ctrl+Del");
		Children.Add(_fold);
		Children.Add(_clear);
		AutomationProperties.SetName(this, name);
		Background = null;
	}

	internal void Glass(ImageSource? picture, Rect whole) => _glass = picture == null ? null : new ImageBrush(picture) { ViewportUnits = BrushMappingMode.Absolute, Viewport = whole, Stretch = Stretch.Fill, Transform = _behind };

	internal void At(double x, double y, double right, double down)
	{
		(_place.X, _place.Y) = (x, y);
		(_behind.X, _behind.Y) = (-x - right, -y - down);
	}

	internal void Say(bool many, bool open, int stands)
	{
		(_many, _open, _stands) = (many, open, stands);
		_fold.Visibility = many && open ? Visibility.Visible : Visibility.Collapsed;
		double high = _l.Mac ? 36.0 : 28.0, right = _wide - (_l.Mac ? 8.0 : 4.0);   // (the x stands over those of the cards)
		(_clear.Width, _clear.Height) = (24.0, 24.0);
		SetLeft(_clear, right - 24.0);
		SetTop(_clear, (high - 24.0) / 2.0);
		(_fold.Width, _fold.Height) = (_fold.Want, Math.Min(_fold.High, 22.0));   // (free space to the card under it)
		SetLeft(_fold, right - 24.0 - 6.0 - _fold.Width);
		SetTop(_fold, Math.Round((high - _fold.Height) / 2.0));
		AutomationProperties.SetName(_draws, _name + ", " + (stands == 1 ? "1 notification" : stands + " notifications") + (many ? open ? ", unfolded" : ", folded" : ""));
		_draws.InvalidateVisual();
	}

	private void Draw(DrawingContext dc)
	{
		double high = _l.Mac ? 36.0 : 28.0, left = _l.Mac ? 12.0 : _l.Metro ? 0.0 : 2.0;
		if (_l.Mac)
		{
			_l.Back(dc, new Rect(0.0, 0.0, _wide, 36.0), _glass, null, 0, false, 18.0);
		}
		else
		{
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, _wide, high));
		}
		NoticesCard.Icon(dc, _l, _icon, _name, false, new Rect(left, high / 2.0 - 8.0, 16.0, 16.0));
		OneLine name = new OneLine(_name, _l.Mac ? _l.Strong : _l.Face, _l.Mac ? 13.0 : 12.0, _l.Mac ? _l.Ink : _l.Ink2, 1.0, _wide - left - 24.0 - 40.0 - (_open && _many ? 96.0 : 0.0));
		name.Draw(dc, left + 24.0, Math.Round((high - name.Height) / 2.0));
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		if (_many)
		{
			e.Handled = true;
			_folds();
		}
	}
}
