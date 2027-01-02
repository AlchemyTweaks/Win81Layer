#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using Rectangle = System.Drawing.Rectangle;
using Screen = System.Windows.Forms.Screen;

namespace Win81Layer;

// The half that draws: one column of banners while there are some, one list while it is open, and nothing at all otherwise.
internal sealed class NoticesSurface : NoticesScreen
{
	internal const string Storms = "ours:storm:";

	private NoticesColumn? _column;

	private NoticesList? _list;

	// --- cards ----------------------------------------------------------------------------------------------------------------------

	internal override NoticeTaken Show(Notice n)
	{
		if (ListOpen)
		{
			return NoticeTaken.List;   // (it comes in the list, which is in front of everybody's eyes)
		}
		if (_column is { Any: true } && _column.Knows(n.Id))
		{
			return Update(n.Id, n);
		}
		if (Storm(n))
		{
			return NoticeTaken.List;
		}
		return Put(n);
	}

	private NoticeTaken Put(Notice n)
	{
		NoticesColumn? c = _column;
		if (c != null)
		{
			return c.Take(n);
		}
		NoticesLook look = new NoticesLook(ShellStyle.Now, GlassBack.On);
		Screen? where = QaSpot == null ? Front() : null;
		c = new NoticesColumn(this, look, QaSpot?.Invoke(look) ?? NoticesSpot.On(look, where!), where);
		_column = c;
		c.Closed += delegate
		{
			if (_column == c)
			{
				_column = null;
				(_storm, _stormCount) = (null, 0);
			}
			Changed();
		};
		try
		{
			NoticeTaken t = c.Take(n);
			c.Present();
			Changed();
			return t;
		}
		catch
		{
			// (a window that could not be made must not stand in the way of the next one)
			_column = null;
			try
			{
				c.Close();
			}
			catch
			{
			}
			Changed();
			throw;
		}
	}

	internal override NoticeTaken Update(string id, Notice n) => _column?.Change(id, n) ?? NoticeTaken.List;

	internal override void TakeAway(string id) => _column?.Away(id);

	internal override void TakeAllAway() => _column?.AllAway(null);

	internal override void UserIsBack() => _column?.UserIsBack();

	internal override void NextCard() => _column?.Next();

	// What the key hook may ask at any time.
	internal void Changed() => Notices.CardsUp = _column is { Any: true };

	// --- many at once ------------------------------------------------------------------------------------------------------------------

	private readonly List<(long At, Notice N)> _recent = new List<(long, Notice)>();

	private Notice? _storm;

	private int _stormCount, _storms;

	private long _stormLast;

	// Six within three seconds make one card that counts them. True: n is one of them.
	private bool Storm(Notice n)
	{
		if (n.Kind is not (NoticeKind.Program or NoticeKind.Balloon) || n.Scenario != NoticeScenario.Normal || n.Stays)
		{
			return false;
		}
		long now = Environment.TickCount64;
		_recent.RemoveAll(r => now - r.At > 3000 && _storm == null);
		if (_storm != null && (now - _stormLast > 3000 || _column == null || !_column.Has(_storm.Id)))
		{
			_storm = null;
			_recent.Clear();
		}
		_recent.Add((now, n));
		// (one chat is one card, however fast somebody writes)
		if (_recent.Where(r => now - r.At <= 3000).Select(static r => r.N.Chat.Length > 0 ? r.N.Program + "|" + r.N.Chat : r.N.Id).Distinct().Count() < 6 && _storm == null)
		{
			return false;
		}
		if (_storm == null && _column is { CanJoin: false })
		{
			return false;   // (nothing moves under the hand: they wait, and those without room are in the list)
		}
		_stormLast = now;
		_stormCount = _recent.Count;
		NoticeShare[] by = _recent.AsEnumerable().Reverse().GroupBy(static r => r.N.Program).Select(static g => new NoticeShare(g.Key, NoticesWords.Clean(g.First().N.Name), g.Count())).OrderByDescending(static s => s.Count).ToArray();
		NoticeSummary sum = new NoticeSummary(NoticeHold.Storm, _stormCount, by);
		bool first = _storm == null;
		_storm = new Notice { Id = first ? Storms + ++_storms : _storm!.Id, Kind = NoticeKind.Summary, Program = Brand.Name, ProgramName = Brand.Name, Summary = sum, Title = sum.Title, Lines = new[] { sum.Text }, When = DateTimeOffset.Now, Silent = n.Silent };
		if (first)
		{
			HashSet<string> ids = _recent.Select(static r => r.N.Id).ToHashSet();
			_column?.Join(x => ids.Contains(x.Id));
			if (Put(_storm) is NoticeTaken.List or NoticeTaken.Failed)
			{
				_storm = null;
			}
		}
		else
		{
			_column?.Change(_storm.Id, _storm);
		}
		return true;
	}

	internal void QaCalm() => (_storm, _stormCount) = (null, _recent.RemoveAll(static _ => true) * 0);

	// --- which screen ----------------------------------------------------------------------------------------------------------------------

	// The one of the window in front; the desktop and the shell itself are everywhere: then the one with the pointer.
	internal static Screen Front()
	{
		nint w = GetForegroundWindow();
		if (w != 0)
		{
			GetWindowThreadProcessId(w, out uint process);
			StringBuilder name = new StringBuilder(64);
			GetClassNameW(w, name, 64);
			if (process != (uint)Environment.ProcessId && name.ToString() is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"))
			{
				return Screen.FromHandle(w);
			}
		}
		return Screen.FromPoint(System.Windows.Forms.Cursor.Position);
	}

	// Where the cards stand on that screen, in pixels; empty: there are none. For the small card of the volume, which comes in the same corner.
	internal static Rectangle Taken(Screen screen) => (Notices.Screen as NoticesSurface)?._column is { Any: true, Where: { } at } c && at.DeviceName == screen.DeviceName ? c.Px : Rectangle.Empty;

	// --- the list ------------------------------------------------------------------------------------------------------------------------------

	internal override bool ListOpen => _list != null;

	private long _left = long.MinValue / 2;

	internal override void ToggleList(Screen? on = null)
	{
		if (_list != null)
		{
			_list.Away();
			return;
		}
		if (on == null && Notices.Engine.Quiet.Why == NoticeHold.Game)
		{
			return;   // (the key, over a game: nothing may come over it)
		}
		if (Environment.TickCount64 - _left < 250)
		{
			return;   // (the press on the sign that opens it had closed it already)
		}
		NoticesLook look = new NoticesLook(ShellStyle.Now, GlassBack.On, list: true);
		Screen? where = QaListSpot == null ? on ?? Front() : null;
		NoticesList l = new NoticesList(look, QaListSpot?.Invoke(look) ?? NoticesSpot.On(look, where!, list: true));
		_list = l;
		l.Closed += delegate
		{
			if (_list == l)
			{
				_list = null;
				_left = l.Left_ ? Environment.TickCount64 : 0;
			}
		};
		try
		{
			_column?.AllAway(NoticeGone.Hand);   // (they are in the list now)
			l.Present();
		}
		catch
		{
			_list = null;
			try
			{
				l.Close();
			}
			catch
			{
			}
			throw;
		}
	}

	// The launcher's own page; a word about a click that leads nowhere would be worse than none.
	internal static void OpenPage(string page)
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			QaPage = page;
			return;
		}
		(Application.Current as App)?.OpenPcSettings(page);
	}

	// --- diagnostics -----------------------------------------------------------------------------------------------------------------------------

	internal static string QaPage = "";

	internal static Func<NoticesLook, NoticesSpot>? QaSpot, QaListSpot;

	internal NoticesColumn? QaColumn => _column;

	internal NoticesList? QaList => _list;

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint w, out uint process);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassNameW(nint w, StringBuilder name, int most);
}
