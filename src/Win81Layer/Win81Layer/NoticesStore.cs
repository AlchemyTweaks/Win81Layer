#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Win81Layer;

// One notification as Windows keeps it. Windows gives a number out twice after a power cut, so only number and arrival together are its name.
internal sealed record NoticeRow(long Number, string Program, string Type, string Tag, string Group, long Arrival, long Expiry, string Xml, IReadOnlyDictionary<string, string>? Values)
{
	internal string Id => Name(Number, Arrival);

	internal bool Condensed => Type != "toast";   // one of many of its program: Windows has thrown its text away

	internal static string Name(long number, long arrival) => number.ToString(CultureInfo.InvariantCulture) + "@" + arrival.ToString("x", CultureInfo.InvariantCulture);

	public override string ToString() => nameof(NoticeRow) + " of " + Program;
}

// What a click needs and nobody sees. As long as its card or its row in the list, in memory.
internal sealed record NoticeSource(bool HasLaunch, string Launch, string Activation, string Xml, bool BannerOnly, bool Live)
{
	internal static readonly NoticeSource None = new NoticeSource(false, "", "", "", false, false);

	public override string ToString() => nameof(NoticeSource);
}

// Windows' own book of notifications, opened to read and closed again for every look: nothing is held, nothing is written. Windows does not
// describe it. What is missing or called otherwise is not guessed at: then Strange is said, and all stays with Windows.
internal sealed class NoticesBook : IDisposable
{
	internal enum Found { Open, Missing, Busy, Strange }

	internal static string Real => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Notifications", "wpndatabase.db");

	private const string Columns = "select n.Id, h.PrimaryId, n.Type, n.Tag, n.[Group], n.ArrivalTime, n.ExpiryTime, n.Payload from Notification n join NotificationHandler h on h.RecordId = n.HandlerId where n.Type like 'toast%'";

	private nint _db;

	private NoticesBook(nint db) => _db = db;

	internal static NoticesBook? Open(string path, out Found found)
	{
		int error = sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out nint db, 0x8001, 0);   // read only, one thread
		NoticesBook book = new NoticesBook(db);
		if (error == 0)
		{
			sqlite3_busy_timeout(db, 400);
			error = sqlite3_prepare_v2(db, Encoding.UTF8.GetBytes(Columns + "\0"), -1, out nint ask, 0);
			sqlite3_finalize(ask);
			error = error != 0 ? error : sqlite3_prepare_v2(db, "select NotificationId, Key, Value from NotificationData\0"u8.ToArray(), -1, out ask, 0);
			sqlite3_finalize(ask);
			error = error != 0 ? error : sqlite3_prepare_v2(db, "select PrimaryId, HandlerType from NotificationHandler\0"u8.ToArray(), -1, out ask, 0);
			sqlite3_finalize(ask);
		}
		found = (error & 0xFF) switch { 0 => Found.Open, 14 => Found.Missing, 1 or 11 or 26 => Found.Strange, _ => Found.Busy };
		if (found == Found.Open)
		{
			return book;
		}
		book.Dispose();
		return null;
	}

	public void Dispose()
	{
		sqlite3_close(_db);
		_db = 0;
	}

	private void Each(string sql, Action<nint> row)
	{
		if (sqlite3_prepare_v2(_db, Encoding.UTF8.GetBytes(sql + "\0"), -1, out nint ask, 0) != 0)
		{
			sqlite3_finalize(ask);
			throw new IOException();
		}
		try
		{
			int step;
			while ((step = sqlite3_step(ask)) == 100)
			{
				row(ask);
			}
			if (step != 101)
			{
				throw new IOException();   // (busy for too long: the next look finds it)
			}
		}
		finally
		{
			sqlite3_finalize(ask);
		}
	}

	private static string Text(nint ask, int column) => Marshal.PtrToStringUTF8(sqlite3_column_text(ask, column)) ?? "";

	// The newest: number and arrival. Rows become visible out of their order, so it is never enough to ask for what is above the last one.
	internal List<(long Number, long Arrival)> Recent()
	{
		List<(long, long)> all = new List<(long, long)>();
		Each("select Id, ArrivalTime from Notification where Id > (select ifnull(max(Id), 0) from Notification) - 400 and Type like 'toast%' order by Id", r => all.Add((sqlite3_column_int64(r, 0), sqlite3_column_int64(r, 1))));
		return all;
	}

	internal long Arrival(long number)
	{
		long at = 0L;
		Each("select ArrivalTime from Notification where Id = " + number.ToString(CultureInfo.InvariantCulture), r => at = sqlite3_column_int64(r, 0));
		return at;
	}

	internal NoticeRow? Row(long number) => Rows(Columns + " and n.Id = " + number.ToString(CultureInfo.InvariantCulture)).FirstOrDefault();

	internal List<NoticeRow> All(int most = 1000) => Rows(Columns + " order by n.ArrivalTime desc, n.Id desc limit " + most.ToString(CultureInfo.InvariantCulture));

	private List<NoticeRow> Rows(string sql)
	{
		List<NoticeRow> all = new List<NoticeRow>();
		Each(sql, delegate(nint r)
		{
			nint body = sqlite3_column_blob(r, 7);
			int length = sqlite3_column_bytes(r, 7);
			byte[] xml = new byte[body == 0 || length is <= 0 or > 1 << 20 ? 0 : length];
			if (xml.Length > 0)
			{
				Marshal.Copy(body, xml, 0, length);
			}
			all.Add(new NoticeRow(sqlite3_column_int64(r, 0), Text(r, 1), Text(r, 2), Text(r, 3), Text(r, 4), sqlite3_column_int64(r, 5), sqlite3_column_int64(r, 6), Encoding.UTF8.GetString(xml), null));
		});
		for (int i = 0; i < all.Count; i++)
		{
			if (all[i].Xml.Contains('{'))
			{
				Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.Ordinal);
				Each("select Key, Value from NotificationData where NotificationId = " + all[i].Number.ToString(CultureInfo.InvariantCulture), r => values[Text(r, 0)] = Text(r, 1));
				all[i] = all[i] with { Values = values.Count > 0 ? values : null };
			}
		}
		return all;
	}

	// Who has ever sent or may: all Windows has a line for.
	internal List<string> Senders()
	{
		List<string> all = new List<string>();
		Each("select PrimaryId from NotificationHandler", r => all.Add(Text(r, 0)));
		return all;
	}

	[DllImport("winsqlite3.dll")] private static extern int sqlite3_open_v2(byte[] path, out nint db, int flags, nint vfs);
	[DllImport("winsqlite3.dll")] private static extern int sqlite3_busy_timeout(nint db, int ms);
	[DllImport("winsqlite3.dll")] private static extern int sqlite3_prepare_v2(nint db, byte[] sql, int length, out nint ask, nint tail);
	[DllImport("winsqlite3.dll")] private static extern int sqlite3_step(nint ask);
	[DllImport("winsqlite3.dll")] private static extern nint sqlite3_column_text(nint ask, int column);
	[DllImport("winsqlite3.dll")] private static extern nint sqlite3_column_blob(nint ask, int column);
	[DllImport("winsqlite3.dll")] private static extern int sqlite3_column_bytes(nint ask, int column);
	[DllImport("winsqlite3.dll")] private static extern long sqlite3_column_int64(nint ask, int column);
	[DllImport("winsqlite3.dll")] private static extern int sqlite3_finalize(nint ask);
	[DllImport("winsqlite3.dll")] private static extern int sqlite3_close(nint db);
}

// From what a program has sent to a Notice. Whoever sent it is not to be trusted: no address is fetched, no file of another PC is opened, and
// what cannot be read gives a notice without words, never none.
internal static class NoticesStore
{
	private const int Letters = 4000;

	internal static (Notice Notice, NoticeSource Source) Read(NoticeRow row, string name, ImageSource? icon, bool pictures = true)
	{
		Notice n = new Notice
		{
			Id = row.Id,
			Number = row.Number,
			Kind = NoticesKnown.TrayNumber(row.Program) != null ? NoticeKind.Balloon : NoticeKind.Program,
			Program = row.Program,
			ProgramName = name,
			Icon = icon,
			Tag = row.Tag,
			Group = row.Group,
			When = At(row.Arrival),
			Expires = row.Expiry > 0L ? At(row.Expiry) : null
		};
		XElement? toast = Parse(row.Xml);
		return toast == null ? (n, NoticeSource.None with { Xml = row.Xml }) : Read(n, row, toast, pictures);
	}

	internal static DateTimeOffset At(long time) => time is > 0L and < 2650467743999999999L ? DateTimeOffset.FromFileTime(time) : DateTimeOffset.FromFileTime(0L);

	internal static XElement? Parse(string xml)
	{
		try
		{
			XmlReaderSettings s = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = false, MaxCharactersInDocument = 1 << 20 };
			using XmlReader r = XmlReader.Create(new StringReader(xml.TrimEnd('\0').TrimStart('\uFEFF')), s);
			return XDocument.Load(r).Root;
		}
		catch (Exception ex) when (ex is XmlException or InvalidOperationException or ArgumentException)
		{
			return null;
		}
	}

	private static string A(XElement? e, string name) => (string?)e?.Attribute(name) ?? "";

	private static bool Yes(string value) => value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1";

	// Without control characters and without the signs that turn the direction of writing round, which can make a text look like another one.
	internal static string Clean(string text, bool lines = false)
	{
		StringBuilder b = new StringBuilder(Math.Min(text.Length, Letters));
		foreach (char c in text)
		{
			if (b.Length >= Letters)
			{
				break;
			}
			if (c is '\u202A' or '\u202B' or '\u202C' or '\u202D' or '\u202E' or '\u2066' or '\u2067' or '\u2068' or '\u2069' or '\uFEFF')
			{
				continue;
			}
			bool gap = char.IsControl(c) || c is ' ' or '\u2028' or '\u2029';
			if (!gap)
			{
				b.Append(c);
			}
			else if (lines && c is '\n' or '\u2028' or '\u2029')
			{
				while (b.Length > 0 && b[^1] == ' ')
				{
					b.Length--;
				}
				b.Append('\n');
			}
			else if (b.Length > 0 && b[^1] is not (' ' or '\n'))
			{
				b.Append(' ');
			}
		}
		if (b.Length > 0 && char.IsHighSurrogate(b[^1]))
		{
			b.Length--;
		}
		return b.ToString().Trim();
	}

	private static (Notice, NoticeSource) Read(Notice n, NoticeRow row, XElement toast, bool pictures)
	{
		XElement[] bindings = toast.Element("visual")?.Elements("binding").ToArray() ?? Array.Empty<XElement>();
		XElement? binding = bindings.FirstOrDefault(static b => A(b, "template").Equals("ToastGeneric", StringComparison.OrdinalIgnoreCase)) ?? bindings.FirstOrDefault();
		bool live = false;
		// (a text that is one name in braces stands for a value the program has sent beside it)
		string Said(string text)
		{
			string t = text.Trim();
			if (t.Length > 2 && t[0] == '{' && t[^1] == '}' && row.Values != null && row.Values.TryGetValue(t[1..^1], out string? value))
			{
				live = true;
				return value;
			}
			return text;
		}
		List<string> texts = new List<string>();
		string from = "";
		int left = Letters;
		string Limit(string s)
		{
			s = s.Length > left ? s[..left] : s;
			left -= s.Length;
			return s;
		}
		bool first = true;
		foreach (XElement t in binding?.Descendants("text") ?? Enumerable.Empty<XElement>())
		{
			if (A(t, "placement").Equals("attribution", StringComparison.OrdinalIgnoreCase))
			{
				from = Limit(Clean(Said(t.Value)));
			}
			else if (first)
			{
				texts.Add(Limit(Clean(Said(t.Value))));
				first = false;
			}
			else
			{
				texts.AddRange(Clean(Said(t.Value), lines: true).Split('\n').Select(static l => l.Trim()).Where(static l => l.Length > 0).Select(Limit));
			}
		}
		NoticePicture? face = null, picture = null;
		if (pictures && binding != null)
		{
			bool generic = A(binding, "template").Equals("ToastGeneric", StringComparison.OrdinalIgnoreCase);
			foreach (XElement i in binding.Descendants("image"))
			{
				string place = A(i, "placement"), words = Clean(A(i, "alt"));
				bool logo = place.Equals("appLogoOverride", StringComparison.OrdinalIgnoreCase) || (!generic && place.Length == 0), hero = place.Equals("hero", StringComparison.OrdinalIgnoreCase);
				if (logo ? face != null : picture != null && !(hero && !picture.Hero))
				{
					continue;
				}
				if (Picture(A(i, "src"), row.Program, logo ? 192 : 1092) is ImageSource image)
				{
					NoticePicture p = new NoticePicture(image, logo && A(i, "hint-crop").Equals("circle", StringComparison.OrdinalIgnoreCase), hero, words);
					(face, picture) = logo ? (p, picture) : (face, p);
				}
			}
		}
		NoticeProgress? progress = null;
		if (binding?.Descendants("progress").FirstOrDefault() is XElement bar)
		{
			string value = Said(A(bar, "value"));
			progress = new NoticeProgress(double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d) ? Math.Clamp(d, 0.0, 1.0) : null,
				Clean(Said(A(bar, "status"))), Clean(Said(A(bar, "title"))), Clean(Said(A(bar, "valueStringOverride"))));
			live |= row.Values != null;
		}
		NoticeScenario scenario = A(toast, "scenario").ToLowerInvariant() switch { "reminder" => NoticeScenario.Reminder, "alarm" => NoticeScenario.Alarm, "incomingcall" => NoticeScenario.Call, "urgent" => NoticeScenario.Urgent, _ => NoticeScenario.Normal };
		XElement? actions = toast.Element("actions"), audio = toast.Element("audio");
		(List<NoticeInput> inputs, List<NoticeButton> buttons) = Actions(actions, row.Program, pictures, Yes(A(toast, "useButtonStyle")));
		string sound = A(audio, "src");
		const string events = "ms-winsoundevent:";
		bool named = sound.StartsWith(events, StringComparison.OrdinalIgnoreCase);
		XElement? header = toast.Element("header");
		string launch = A(toast, "launch"), kind = A(toast, "activationType");
		n = n with
		{
			Title = texts.Count > 0 ? texts[0] : "",
			Lines = texts.Skip(1).ToArray(),
			From = from,
			Face = face,
			Picture = picture,
			Progress = progress,
			Inputs = inputs,
			Buttons = buttons,
			Scenario = scenario,
			Long = A(toast, "duration").Equals("long", StringComparison.OrdinalIgnoreCase),
			Silent = Yes(A(audio, "silent")),
			Sound = named ? sound[events.Length..] is string s && s.StartsWith("Notification.", StringComparison.OrdinalIgnoreCase) ? Clean(s["Notification.".Length..]) : "" : "",
			SoundFile = named || sound.Length == 0 ? "" : Local(sound, row.Program) is string file && File.Exists(file) ? file : "",
			Rings = scenario is NoticeScenario.Call or NoticeScenario.Alarm || Yes(A(audio, "loop")) || (named && sound.Contains(".Looping.", StringComparison.OrdinalIgnoreCase)),
			// (as in Windows: these wait for an answer, a reminder only when it has something to press)
			Stays = scenario is NoticeScenario.Call or NoticeScenario.Alarm || (scenario == NoticeScenario.Reminder && buttons.Count > 0),
			Shown = DateTimeOffset.TryParse(A(toast, "displayTimestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTimeOffset shown) ? shown : null,
			Header = header == null || A(header, "id").Length == 0 ? null : new NoticeHeader(A(header, "id"), Clean(A(header, "title")))
		};
		return (n, new NoticeSource(toast.Attribute("launch") != null, launch, kind.ToLowerInvariant(), row.Xml, row.Xml.Contains("bannerOnly=\"true\"", StringComparison.OrdinalIgnoreCase), live));
	}

	private static (List<NoticeInput>, List<NoticeButton>) Actions(XElement? actions, string program, bool pictures, bool styled)
	{
		List<NoticeInput> inputs = new List<NoticeInput>();
		List<NoticeButton> buttons = new List<NoticeButton>();
		foreach (XElement i in actions?.Elements("input").Take(5) ?? Enumerable.Empty<XElement>())
		{
			NoticeChoice[]? choices = !A(i, "type").Equals("selection", StringComparison.OrdinalIgnoreCase) ? null : i.Elements("selection").Take(5).Select(static c => new NoticeChoice(A(c, "id"), Clean(A(c, "content")))).Where(static c => c.Id.Length > 0).ToArray();
			if (A(i, "id").Length > 0 && choices is not { Length: 0 })
			{
				inputs.Add(new NoticeInput(A(i, "id"), Clean(A(i, "title")), Clean(A(i, "placeHolderContent")), A(i, "defaultInput") is { Length: > 0 } v ? choices == null ? Clean(v) : v : choices?[0].Id ?? "", choices));
			}
		}
		foreach (XElement b in actions?.Elements("action").Take(5) ?? Enumerable.Empty<XElement>())
		{
			string kind = A(b, "activationType").ToLowerInvariant(), to = A(b, "arguments"), words = Clean(A(b, "content")), tone = A(b, "hint-buttonStyle");
			NoticeAct act = kind switch { "protocol" => NoticeAct.Link, "background" => NoticeAct.Background, "system" => to.Equals("snooze", StringComparison.OrdinalIgnoreCase) ? NoticeAct.Snooze : NoticeAct.Dismiss, _ => NoticeAct.Program };
			buttons.Add(new NoticeButton(words.Length > 0 ? words : act switch { NoticeAct.Snooze => "Snooze", NoticeAct.Dismiss => "Dismiss", _ => Clean(A(b, "hint-toolTip")) }, to, act,
				!styled ? NoticeTone.Plain : tone.Equals("Success", StringComparison.OrdinalIgnoreCase) ? NoticeTone.Good : tone.Equals("Critical", StringComparison.OrdinalIgnoreCase) ? NoticeTone.Danger : NoticeTone.Plain,
				A(b, "placement").Equals("contextMenu", StringComparison.OrdinalIgnoreCase), A(b, "hint-inputId"), pictures ? Picture(A(b, "imageUri"), program, 64) : null, Clean(A(b, "hint-toolTip"))));
		}
		return (inputs, buttons);
	}

	// --- pictures and sounds: files of this PC only ---

	// The file an address in a notification means. Null: none of this PC. An address of the net is not fetched, and a file on another PC is
	// never asked for: asking already tells that PC who is here.
	internal static string? Local(string address, string program)
	{
		try
		{
			string path = address.Trim();
			if (path.StartsWith("ms-appx:", StringComparison.OrdinalIgnoreCase) || path.StartsWith("ms-appdata:", StringComparison.OrdinalIgnoreCase))
			{
				return NoticesKnown.IsPackaged(program) ? InPackage(new Uri(path), NoticesKnown.Family(program)) : null;
			}
			if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
			{
				Uri u = new Uri(path);
				if (u.IsUnc || u.Host.Length > 0)
				{
					return null;
				}
				path = u.LocalPath;
			}
			if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/') || path.AsSpan(2).ContainsAny(":*?\"<>|"))
			{
				return null;
			}
			path = Path.GetFullPath(path);
			return new DriveInfo(path[..1]).DriveType is DriveType.Network or DriveType.NoRootDirectory ? null : path;
		}
		catch (Exception)
		{
			return null;   // (an address can be made so that Windows' own reader of addresses falls over it, with a mistake nobody has named)
		}
	}

	private static string? InPackage(Uri u, string family)
	{
		string inside = Uri.UnescapeDataString(u.AbsolutePath).Replace('/', '\\').TrimStart('\\'), root;
		if (u.Scheme == "ms-appdata")
		{
			int slash = inside.IndexOf('\\');
			string? part = slash < 0 ? null : inside[..slash].ToLowerInvariant() switch { "local" => "LocalState", "roaming" => "RoamingState", "temp" => "TempState", _ => null };
			if (part == null)
			{
				return null;
			}
			root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", family, part);
			inside = inside[(slash + 1)..];
		}
		else if (PackageFolder(family) is string folder)
		{
			root = folder;
		}
		else
		{
			return null;
		}
		string path = Path.GetFullPath(Path.Combine(root, inside));
		if (!path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
		{
			return null;   // (out of its own folder by "..")
		}
		if (File.Exists(path) || Path.GetDirectoryName(path) is not string dir || !Directory.Exists(dir))
		{
			return path;
		}
		// (a picture of a package is often there only for the sizes of a screen: "logo.scale-200.png")
		return Directory.EnumerateFiles(dir, Path.GetFileNameWithoutExtension(path) + ".*" + Path.GetExtension(path)).OrderByDescending(static f => f.Contains("scale-200", StringComparison.OrdinalIgnoreCase)).FirstOrDefault() ?? path;
	}

	internal static string? PackageFolder(string family)
	{
		int count = 0, letters = 0;
		if (GetPackagesByPackageFamily(family, ref count, null, ref letters, null) != 122 || count == 0)
		{
			return null;
		}
		nint[] names = new nint[count];
		char[] buffer = new char[letters];
		GCHandle held = GCHandle.Alloc(buffer, GCHandleType.Pinned);
		try
		{
			if (GetPackagesByPackageFamily(family, ref count, names, ref letters, buffer) != 0 || Marshal.PtrToStringUni(names[0]) is not string full)
			{
				return null;
			}
			int length = 1024;
			char[] path = new char[length];
			return GetPackagePathByFullName(full, ref length, path) == 0 ? new string(path, 0, Math.Max(0, length - 1)) : null;
		}
		finally
		{
			held.Free();
		}
	}

	// Read whole and at once (some programs delete theirs after a few seconds), and small: no larger than it is drawn.
	internal static ImageSource? Picture(string address, string program, int widest)
	{
		try
		{
			if (address.Length == 0 || Local(address, program) is not string file)
			{
				return null;
			}
			FileInfo f = new FileInfo(file);
			if (!f.Exists || f.Length is 0L or > 24L << 20)
			{
				return null;
			}
			using FileStream s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			BitmapFrame size = BitmapFrame.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
			if (size.PixelWidth is < 1 or > 16384 || size.PixelHeight is < 1 or > 16384)
			{
				return null;
			}
			s.Position = 0L;
			BitmapImage b = new BitmapImage();
			b.BeginInit();
			b.CacheOption = BitmapCacheOption.OnLoad;
			b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
			if (size.PixelWidth > widest)
			{
				b.DecodePixelWidth = widest;
			}
			b.StreamSource = s;
			b.EndInit();
			b.Freeze();
			return b;
		}
		catch (Exception)
		{
			return null;   // (whatever is wrong with a file of somebody else: then there is no picture)
		}
	}

	// --- who it is from ---

	internal static string NameOf(string program)
	{
		try
		{
			if (NoticesKnown.TrayNumber(program) is string number)
			{
				return TrayProgram(number) is string exe ? File.Exists(exe) && System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileDescription is { Length: > 0 and < 60 } said ? said.Trim() : Path.GetFileNameWithoutExtension(exe) : "Notification area";
			}
			if (Identity(program)?.Name is { Length: > 0 } own)
			{
				return own;
			}
			return WidgetNotes.NameFromShell(program) ?? WidgetNotes.Plain(program);
		}
		catch (Exception)
		{
			return WidgetNotes.Plain(program);
		}
	}

	internal static ImageSource? IconOf(string program, int px)
	{
		try
		{
			if (NoticesKnown.TrayNumber(program) is string number)
			{
				return TrayProgram(number) is string exe && File.Exists(exe) ? AppIconOverrides.ResolveByExe(exe) ?? AppInventory.LoadIconExact(exe, px) : null;
			}
			if (AppIconOverrides.ResolveByAumid(program) is ImageSource chosen)
			{
				return chosen;
			}
			if (Identity(program)?.Icon is { Length: > 0 } file && Picture(file, program, px * 2) is ImageSource own)
			{
				return own;
			}
			return AppInventory.LoadIconExact(AppLauncher.AppsFolderPrefix + program, px);
		}
		catch (Exception)
		{
			return null;
		}
	}

	// What a program without a shortcut has said about itself.
	private static (string? Name, string? Icon)? Identity(string program)
	{
		using RegistryKey? k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\AppUserModelId\" + program) ?? Registry.LocalMachine.OpenSubKey(@"Software\Classes\AppUserModelId\" + program);
		return k == null ? null : (k.GetValue("DisplayName") as string is { } n && !n.StartsWith('@') ? Clean(n) : null, k.GetValue("IconUri") as string);
	}

	// The program behind the message of a tray icon, from Windows' own list: no process is opened for it.
	internal static string? TrayProgram(string number)
	{
		using RegistryKey? k = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings\" + number);
		if (k?.GetValue("ExecutablePath") is not string path || path.Length < 4)
		{
			return null;
		}
		int end = path[0] == '{' ? path.IndexOf('}') : -1;   // "{folder's number}\program.exe"
		if (end > 0 && Guid.TryParse(path[..(end + 1)], out Guid folder) && SHGetKnownFolderPath(ref folder, 0u, 0, out nint at) == 0)
		{
			path = Marshal.PtrToStringUni(at) + path[(end + 1)..];
			Marshal.FreeCoTaskMem(at);
		}
		return path;
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetPackagesByPackageFamily(string family, ref int count, nint[]? names, ref int letters, [Out] char[]? buffer);
	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetPackagePathByFullName(string name, ref int length, [Out] char[] path);
	[DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath(ref Guid folder, uint flags, nint token, out nint path);
}
