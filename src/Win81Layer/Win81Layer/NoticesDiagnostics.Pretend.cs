#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Security;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Win81Layer;

// A made-up Windows for the checks of the engine: a clock that is turned by hand, a registry key of its own, and Windows' book in memory (no file).
// It does what was measured of the real one: it reads the switch of a program some time after a notification came, shows a banner of its own if
// that is on, writes the time below the program's key, and its rows can be read in any order.
internal static partial class NoticesDiagnostics
{
	private static readonly List<string> AllSaid = new List<string>();   // the log of every part

	private static int _pretends;

	private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.Background);

	private sealed class Sent
	{
		internal long Number, Arrival;

		internal string Program = "", Title = "";

		internal bool Windows;   // shown by Windows

		internal DateTimeOffset Up, Down;

		internal string Id => NoticeRow.Name(Number, Arrival);
	}

	private sealed class Bell : IDisposable
	{
		internal DateTimeOffset Due;

		internal Action Act = static () => { };

		internal bool Off;

		public void Dispose() => Off = true;
	}

	private class Pretend : NoticesWorld, IDisposable
	{
		internal const string Words = "zqxword";   // in every title, text and name of a chat, so that they can be looked for in the log

		private const string Above = @"Software\Win81Layer.Test";

		internal readonly string Root = Above + "\\" + Environment.ProcessId + "-" + ++_pretends;

		internal readonly string Path = "/pretend" + Environment.ProcessId + "-" + _pretends;   // (in memory, as long as this one is open)

		private static nint _usual;

		private nint _db;

		internal DateTimeOffset At = new DateTimeOffset(new DateTime(2026, 3, 4, 10, 0, 0, DateTimeKind.Local));

		internal readonly List<Bell> Bells = new List<Bell>();

		internal readonly List<Sent> All = new List<Sent>();

		internal readonly List<string> Said = new List<string>();

		internal readonly AppSettings Kept = new AppSettings { OwnNotices = true };

		internal long Next = 100L;

		internal NoticesBook.Found? Instead;   // in place of the book

		internal Action? Told, ToldLost, ToldAnew, ToldBack;

		internal bool NoWatch, NoService, Slow;   // the key, and the service, cannot be listened to; what is asked beside the row comes late

		internal readonly List<Action> Late = new List<Action>();   // ... when this is called

		internal Action<string>? Asked;   // before one of these is answered: "name", "icon", "receiver", "around"

		internal Action<int>? Opens;   // ... and the book is opened, for the how manyth time

		internal int Books;

		internal readonly List<bool> Quieted = new List<bool>();

		internal Action<NoticesPlace, string?>? ToldNew;

		internal readonly Dictionary<NoticesPlace, List<string>> Places = new Dictionary<NoticesPlace, List<string>> { [NoticesPlace.Tray] = new List<string>(), [NoticesPlace.Registered] = new List<string>(), [NoticesPlace.Menu] = new List<string>() };

		internal int AskedWindow;   // how often the engine looked for a banner of Windows

		internal Action<bool>? ToldSession;

		internal bool IsUnlocked = true, IsWatched = true, Touched = true;

		internal TimeSpan Since = TimeSpan.FromHours(1.0);

		internal NoticeNow Scene = new NoticeNow { Recording = false };

		internal (string, string, DateTimeOffset?)? Focus;

		internal Func<string, NoticeReceiver?> Receives = static _ => new NoticeReceiver(Guid.Empty, "made up", false);

		internal bool Running = true;

		internal Func<int, NoticeDone> Clicks = static _ => NoticeDone.Place;

		internal readonly List<(string Id, int Button, string Answers)> Clicked = new List<(string, int, string)>();

		internal readonly List<NoticeStep> Ways = new List<NoticeStep>();   // ... and the way each of them would take

		internal readonly List<long> Removed = new List<long>();

		internal readonly List<(string Program, string Tag, DateTimeOffset At)> Planned = new List<(string, string, DateTimeOffset)>();

		internal bool Plans = true;

		internal Pretend()
		{
			if (_pretends == 1)
			{
				_usual = sqlite3_vfs_find(null);
			}
			sqlite3_vfs_register(sqlite3_vfs_find("memdb\0"u8.ToArray()), 1);
			sqlite3_open_v2(Encoding.UTF8.GetBytes(Path + "\0"), out _db, 6, 0);
			Exec(_db, "pragma busy_timeout=3000;");
			Tables(_db);
			NoticesSwitch.Root = Root;
			NoticesSwitch.Clock = () => Now.ToFileTime();
			NoticesSwitch.Step = null;
			NoticesSwitch.Anew();
			Registry.CurrentUser.CreateSubKey(Root + @"\Settings").Dispose();
			Notices.Thread = Dispatcher.CurrentDispatcher;
		}

		internal static bool Idle(NoticesWatch e) => !(bool)typeof(NoticesWatch).GetField("_busy", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(e)!;

		// Its row runs on another thread in some parts: what it still does there would give back what the next part has taken (there is one switch for
		// all of them; a real launcher has one engine, and ends with it).
		internal static void Ended(NoticesWatch e)
		{
			e.Close();
			T.Until(() => Idle(e), 20000);
		}

		public virtual void Dispose()
		{
			if (NoticesWatch.Current is NoticesWatch e)
			{
				Ended(e);
			}
			NoticesSwitch.Back();
			Pump();
			sqlite3_close(_db);
			sqlite3_vfs_register(_usual, 1);
			NoticesSwitch.Root = null;
			NoticesSwitch.Step = null;
			NoticesSwitch.Clock = static () => DateTime.UtcNow.ToFileTimeUtc();
			Notices.Thread = null;
			Registry.CurrentUser.DeleteSubKeyTree(Root, throwOnMissingSubKey: false);
			using (RegistryKey? above = Registry.CurrentUser.OpenSubKey(Above))
			{
				if (above is not { SubKeyCount: 0, ValueCount: 0 })
				{
					return;
				}
			}
			Registry.CurrentUser.DeleteSubKey(Above, throwOnMissingSubKey: false);
		}

		// --- the clock ---

		internal override DateTimeOffset Now => At;

		internal override void Run(Action act) => act();

		internal override bool Beside<T>(Func<T?> ask, out T? got, Action<T?> late) where T : class
		{
			T? answer = null;
			try
			{
				answer = ask();
			}
			catch (Exception)
			{
			}
			got = Slow ? null : answer;
			if (Slow)
			{
				Late.Add(() => late(answer));
			}
			return !Slow;
		}

		internal override void Quiets(bool ours) => Quieted.Add(ours);

		internal override IDisposable After(TimeSpan time, Action act)
		{
			Bell b = new Bell { Due = At + (time > TimeSpan.Zero ? time : TimeSpan.Zero), Act = act };
			Bells.Add(b);
			return b;
		}

		// Time goes by: everything that is due in it happens in its order. Without pump the thread of the screen stands still.
		internal void Go(double ms, bool pump = true)
		{
			DateTimeOffset end = At.AddMilliseconds(ms);
			if (pump)
			{
				Pump();
			}
			while (true)
			{
				Bells.RemoveAll(static b => b.Off);
				Bell? next = Bells.Where(b => b.Due <= end).MinBy(static b => b.Due);
				if (next == null)
				{
					break;
				}
				At = next.Due > At ? next.Due : At;
				Bells.Remove(next);
				next.Act();
				if (pump)
				{
					Pump();
				}
			}
			At = end > At ? end : At;   // (what was due in it may have let more time go by)
		}

		internal int Waiting => Bells.Count(static b => !b.Off);

		// --- the book ---

		internal static void Tables(nint db) => Exec(db, "create table NotificationHandler(RecordId integer primary key, PrimaryId text, WNSId text, HandlerType text);"
			+ "create table Notification([Order] integer primary key, Id integer unique, HandlerId integer, ActivityId text, Type text, Payload blob, Tag text, [Group] text, ExpiryTime int64, ArrivalTime int64);"
			+ "create table NotificationData(NotificationId integer, Key text, Value text);");

		internal static void Exec(nint db, string sql)
		{
			if (sqlite3_exec(db, Encoding.UTF8.GetBytes(sql + "\0"), 0, 0, 0) is not 0 and int error)
			{
				throw new InvalidOperationException("the made-up book: " + error);
			}
		}

		internal void Sql(string sql) => Exec(_db, sql);

		private static string Q(string s) => "'" + s.Replace("'", "''") + "'";

		internal static string Insert(long number, string program, string type, string tag, string group, long arrival, long expiry, string xml, string handler = "app:desktop") =>
			$"insert into NotificationHandler(PrimaryId, HandlerType) select {Q(program)}, {Q(handler)} where not exists(select 1 from NotificationHandler where PrimaryId = {Q(program)});"
			+ $"insert into Notification(Id, HandlerId, Type, Payload, Tag, [Group], ExpiryTime, ArrivalTime) select {number}, RecordId, {Q(type)}, x'{Convert.ToHexString(Encoding.UTF8.GetBytes(xml))}', {Q(tag)}, {Q(group)}, {expiry}, {arrival} from NotificationHandler where PrimaryId = {Q(program)};";

		internal void Delete(Sent s) => Sql("delete from Notification where Id = " + s.Number);

		internal override NoticesBook? Book(out NoticesBook.Found found)
		{
			Opens?.Invoke(++Books);
			if (Instead is NoticesBook.Found f)
			{
				found = f;
				return null;
			}
			return NoticesBook.Open(Path, out found);
		}

		// --- Windows itself ---

		internal RegistryKey? Key(string program, bool write = false) => write ? Registry.CurrentUser.CreateSubKey(Root + @"\Settings\" + program) : Registry.CurrentUser.OpenSubKey(Root + @"\Settings\" + program);

		// A program Windows knows already; null leaves a value out.
		internal void Has(string program, int? banner = null, string? sound = null, int? enabled = null, int? inList = null, long? added = null)
		{
			using RegistryKey k = Key(program, write: true)!;
			void Put(string name, object? value, RegistryValueKind kind)
			{
				if (value != null)
				{
					k.SetValue(name, value, kind);
				}
			}
			Put("ShowBanner", banner, RegistryValueKind.DWord);
			Put("SoundFile", sound, RegistryValueKind.String);
			Put("Enabled", enabled, RegistryValueKind.DWord);
			Put("ShowInActionCenter", inList, RegistryValueKind.DWord);
			Put("LastNotificationAddedTime", added, RegistryValueKind.QWord);
		}

		internal bool On(string program)
		{
			using RegistryKey? k = Key(program);
			return k?.GetValue("ShowBanner") is not 0 && k?.GetValue("Enabled") is not 0;
		}

		internal object? Value(string program, string name)
		{
			using RegistryKey? k = Key(program);
			return k?.GetValue(name);
		}

		internal string? NoteOf(string program)
		{
			using RegistryKey? k = Registry.CurrentUser.OpenSubKey(Root + @"\Notices\Was");
			return k?.GetValue(program) as string;
		}

		internal int Notes
		{
			get
			{
				using RegistryKey? k = Registry.CurrentUser.OpenSubKey(Root + @"\Notices\Was");
				return k?.ValueCount ?? 0;
			}
		}

		// Everything below the made-up key of Windows, as text.
		internal string Look()
		{
			StringBuilder b = new StringBuilder();
			void Of(RegistryKey k, string path)
			{
				foreach (string n in k.GetValueNames().Order(StringComparer.Ordinal))
				{
					b.Append(path).Append(':').Append(n).Append('=').Append(k.GetValueKind(n)).Append(' ').Append(k.GetValue(n)).Append('\n');
				}
				foreach (string n in k.GetSubKeyNames().Order(StringComparer.Ordinal))
				{
					using RegistryKey? sub = k.OpenSubKey(n);
					if (sub != null)
					{
						b.Append(path).Append('\\').Append(n).Append('\n');
						Of(sub, path + "\\" + n);
					}
				}
			}
			using RegistryKey? all = Registry.CurrentUser.OpenSubKey(Root + @"\Settings");
			if (all != null)
			{
				Of(all, "");
			}
			return b.ToString();
		}

		// A program is seen for the first time at one of the places.
		internal void Appears(NoticesPlace where, string program)
		{
			if (Places.TryGetValue(where, out List<string>? all))
			{
				all.Add(program);
			}
			ToldNew?.Invoke(where, where == NoticesPlace.Menu ? program : null);
		}

		// All times in milliseconds after it came: its row can be read, Windows looks at the switch, its banner is on the screen, its service
		// writes below the program's key and everybody is told. Windows makes the key of a program in the moment it looks at it, if there is none
		// yet, and shows its banner then. Nowhere: a program that is written down at no place. Nothing is shown and nobody is told.
		internal Sent Send(string program, string title, string text = "", string tag = "", string group = "", double readable = 0.0, double reads = 60.0, double tells = 90.0, double shows = 350.0,
			string more = "", string attributes = "", string? xml = null, string type = "toast", double lives = 0.0, long? number = null, bool nowhere = false)
		{
			Sent s = new Sent { Number = number ?? Next++, Arrival = At.ToFileTime(), Program = program, Title = title };
			DateTimeOffset came = At;
			All.Add(s);
			xml ??= Toast(title, text, more, attributes);
			string row = Insert(s.Number, program, type, tag, group, s.Arrival, lives > 0.0 ? At.AddMilliseconds(lives).ToFileTime() : 0L, xml);
			At_(readable, () => Sql(row));
			if (nowhere)
			{
				return s;
			}
			At_(reads, delegate
			{
				if (On(program))
				{
					(s.Windows, s.Up, s.Down) = (true, came.AddMilliseconds(shows), came.AddMilliseconds(shows + 5000.0));
				}
				Key(program, write: true)!.Dispose();
			});
			At_(tells, delegate
			{
				Has(program, added: s.Arrival);
				Told?.Invoke();
			});
			return s;

			void At_(double ms, Action what)
			{
				if (ms <= 0.0)
				{
					what();
				}
				else
				{
					Bells.Add(new Bell { Due = came.AddMilliseconds(ms), Act = what });
				}
			}
		}

		internal static string E(string s) => SecurityElement.Escape(s);

		internal static string Toast(string title, string text = "", string more = "", string attributes = "") =>
			$"<toast {attributes}><visual><binding template=\"ToastGeneric\"><text>{E(title)}</text>{(text.Length > 0 ? "<text>" + E(text) + "</text>" : "")}</binding></visual>{more}</toast>";

		// How often somebody could see it: in a banner of Windows, and on a card of ours that stayed.
		internal int Seen(NoticesSample.Paper p, Sent s)
		{
			int ours = p.Told.Count(t => t.What == "show " + s.Id || t.What == "update " + s.Id);
			return (s.Windows ? 1 : 0) + (p.Told.Exists(t => t.What == "away " + s.Id) && s.Windows ? 0 : ours);
		}

		// --- what the engine asks ---

		internal override AppSettings Settings => Kept;

		internal override void Save(Action<AppSettings> change) => change(Kept);

		private sealed class Ends : IDisposable
		{
			internal Action How = static () => { };

			public void Dispose() => How();
		}

		internal override IDisposable? Written(Action told, Action lost)
		{
			if (NoWatch)
			{
				return null;
			}
			(Told, ToldLost) = (told, lost);
			return new Ends { How = () => (Told, ToldLost) = (null, null) };
		}

		internal override IDisposable? Anew(Action told)
		{
			if (NoService)
			{
				return null;
			}
			ToldAnew = told;
			return new Ends { How = () => ToldAnew = null };
		}

		internal override IDisposable? Comes(Action<NoticesPlace, string?> told)
		{
			ToldNew = told;
			return new Ends { How = () => ToldNew = null };
		}

		internal override IEnumerable<string> Names(NoticesPlace where) => Places.TryGetValue(where, out List<string>? all) ? all.ToArray() : Array.Empty<string>();

		internal override IDisposable? Session(Action<bool> locked)
		{
			ToldSession = locked;
			return new Ends { How = () => ToldSession = null };
		}

		internal override IDisposable? Presence(Action back)
		{
			ToldBack = back;
			return new Ends { How = () => ToldBack = null };
		}

		internal void Lock(bool on)
		{
			IsUnlocked = !on;
			ToldSession?.Invoke(on);
		}

		internal override bool Unlocked => IsUnlocked;

		internal override bool Watched => IsWatched;

		internal override TimeSpan SignedIn => Since;

		internal override bool UserTouched => Touched;

		internal override NoticeNow Around()
		{
			Asked?.Invoke("around");
			return Scene;
		}

		internal override (string Id, string Name, DateTimeOffset? Ends)? Mode => Focus;

		internal override bool WindowsShowsOne()
		{
			AskedWindow++;
			return All.Exists(s => s.Windows && s.Up <= At && At < s.Down);
		}

		internal override string NameOf(string program)
		{
			Asked?.Invoke("name");
			return program[(program.LastIndexOf('.') + 1)..];
		}

		internal override ImageSource? IconOf(string program) => Icon;

		internal ImageSource? Icon;

		internal override NoticeReceiver? Receiver(string program)
		{
			Asked?.Invoke("receiver");
			return Receives(program);
		}

		internal override bool Runs(string program, NoticeReceiver receiver) => Running;

		internal Func<string, bool>? Scheme;

		internal override bool Registered(string scheme) => Scheme?.Invoke(scheme) ?? scheme is "https" or "http" or "claude" or "zqx";

		internal override Task<NoticeDone> Click(Notice n, NoticeSource s, int button, IReadOnlyDictionary<string, string> answers)
		{
			Clicked.Add((n.Id, button, string.Join(",", answers.Select(static a => a.Key + "=" + a.Value))));
			Ways.Add(NoticesClick.Route(n, s, Receives(n.Program), Running, button, answers.Count > 0, Registered));
			return Task.FromResult(Clicks(button));
		}

		internal override bool Remove(long number)
		{
			Removed.Add(number);
			Sql("delete from Notification where Id = " + number.ToString(CultureInfo.InvariantCulture));
			return true;
		}

		internal override bool Later(string program, string xml, string tag, string group, DateTimeOffset at)
		{
			if (Plans)
			{
				Planned.Add((program, tag, at));
			}
			return Plans;
		}

		internal override void Log(string what)
		{
			lock (AllSaid)
			{
				Said.Add(what);
				AllSaid.Add(what);
			}
		}

		internal (NoticesWatch Engine, NoticesSample.Paper Paper) Begin()
		{
			NoticesSample.Paper p = new NoticesSample.Paper();
			Notices.Screen = p;
			NoticesSwitch.Anew();   // (a new launcher)
			NoticesWatch e = NoticesWatch.Begin(false, this);
			Notices.Engine = e;
			NoticesSwitch.Keep("Told", 1L);   // (the card of the first time has a check of its own)
			Go(0.0);
			return (e, p);
		}
	}

	[DllImport("winsqlite3.dll")] private static extern nint sqlite3_vfs_find(byte[]? name);
	[DllImport("winsqlite3.dll")] private static extern int sqlite3_vfs_register(nint vfs, int usual);
	[DllImport("winsqlite3.dll")] private static extern int sqlite3_open_v2(byte[] path, out nint db, int flags, nint vfs);
	[DllImport("winsqlite3.dll")] private static extern int sqlite3_exec(nint db, byte[] sql, nint each, nint context, nint error);
	[DllImport("winsqlite3.dll")] private static extern int sqlite3_close(nint db);
}
