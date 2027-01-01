#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Win81Layer;

// ===== a line to an assistant: what is typed opens as a new chat in the browser of the user's choice (or in the assistant's own
// program). Nothing is sent or kept while it is typed, and no account or key is needed here.

internal sealed class AskView : SearchView
{
	// Ask: the address the words are put after; "" when the service takes none (Gemini), or stops to warn about words that come
	// with a link (Claude): then they wait on the clipboard, and stay out of the browser's history too.
	internal sealed record Service(string Id, string Name, string Ask, string Home, (string Name, int Glyph, string Link)[] Places, string App = "");

	internal static readonly Service[] Services =
	{
		new Service("claude", "Claude", "", "https://claude.ai/new", new[] { ("New chat", 0xE710, "https://claude.ai/new"), ("Chats", 0xE8BD, "https://claude.ai/recents"), ("Projects", 0xE8B7, "https://claude.ai/projects") }, "claude"),
		new Service("chatgpt", "ChatGPT", "https://chatgpt.com/?q=", "https://chatgpt.com/", new[] { ("New chat", 0xE710, "https://chatgpt.com/"), ("Web", 0xE774, "https://chatgpt.com/?hints=search"), ("Library", 0xE8B9, "https://chatgpt.com/library") }),
		new Service("perplexity", "Perplexity", "https://www.perplexity.ai/search?q=", "https://www.perplexity.ai/", new[] { ("New", 0xE710, "https://www.perplexity.ai/"), ("Library", 0xE8F1, "https://www.perplexity.ai/library"), ("Discover", 0xE774, "https://www.perplexity.ai/discover") }),
		new Service("gemini", "Gemini", "", "https://gemini.google.com/app", new[] { ("New chat", 0xE710, "https://gemini.google.com/app"), ("Gems", 0xE734, "https://gemini.google.com/gems/view"), ("AI Studio", 0xE943, "https://aistudio.google.com/") })
	};

	private readonly string _usual;

	internal AskView(string usual) => _usual = usual;

	private Service Which => Services.FirstOrDefault(s => s.Id == Item.Get("service")) ?? Services.First(s => s.Id == _usual);

	// Its own program, when it is installed and chosen: the address with the program's own beginning.
	private bool InApp => Which.App.Length > 0 && Item.Get("in") == "app" && HasApp(Which.App);

	internal static bool HasApp(string scheme)
	{
		try
		{
			using RegistryKey? k = Registry.ClassesRoot.OpenSubKey(scheme + "\\shell\\open\\command");
			return scheme.Length > 0 && Runs(k?.GetValue("") as string);
		}
		catch
		{
			return false;
		}
	}

	// (after an uninstall the command may still be registered)
	internal static bool Runs(string? command) => Browsers.Split(command).Exe is { Length: > 0 } exe && File.Exists(exe);

	internal static string Link(Service s, string text)
	{
		text = text.Trim();
		return text.Length == 0 || s.Ask.Length == 0 ? s.Home : s.Ask + Uri.EscapeDataString(text);
	}

	protected override string Says => "Ask " + Which.Name;

	protected override int SignOf => 0xE8BD;

	protected override void Go(string? where = null)
	{
		string text = Typed;
		if (where == null && text.Trim().Length == 0)
		{
			return;
		}
		Service s = Which;
		string link = where ?? Link(s, text);
		if (where == null && s.Ask.Length == 0 && !Sample && OpenForTest == null && !SettingsStore.ReadOnlyDiagnostics)
		{
			try
			{
				Clipboard.SetText(text.Trim());   // this one takes no words from a link: they are ready to paste
			}
			catch
			{
			}
		}
		if (InApp && OpenForTest == null && !Sample && !SettingsStore.ReadOnlyDiagnostics && link.StartsWith("https://claude.ai/", StringComparison.Ordinal))
		{
			string own = "claude://" + link.Substring(8);
			ShellLaunch.Run(delegate
			{
				if (!AppLauncher.TryLaunch(own, null, null, false, out _))
				{
					Logger.Log("Widgets: the assistant's program did not open");   // (the error would name the whole address, with what was typed)
				}
			});
			Written();
			return;
		}
		Send(link);
	}

	internal override string? Called => Which.Name;

	internal override FrameworkElement Build() => Size == "S" ? Bar() : Wide(Which.Places.Select(p => (p.Link, p.Name, p.Glyph)));

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Sub("Assistant", 0xE8BD, Services.Select(s => (object)TaskbarContextMenu.Choice(s.Name, s == Which, delegate { Choose("service", s.Id == _usual ? null : s.Id); })).ToArray()));
		if (HasApp(Which.App))
		{
			m.Items.Add(TaskbarContextMenu.Choice("Open in the " + Which.Name + " app", InApp, delegate { Choose("in", InApp ? null : "app"); }));
		}
		m.Items.Add(TaskbarContextMenu.Sub("Browser", 0xE774, BrowserRows().Cast<object>().ToArray()));
	}
}

// ===== Google Drive: new files, the drive itself and, where Google's own program shows it as a drive, how full it is and what
// changed last. No account is asked for: everything opens in the user's own browser or from their own drive.

internal sealed class DriveView : WidgetView
{
	internal sealed record Seen(string Root, long Free, long All, (string Name, string Path, DateTime When)[] Last);

	private Grid? _host;

	private Seen? _seen;

	private bool _read;

	private string _shown = "?";

	private static readonly (string Name, int Glyph, string Link)[] New = { ("Doc", 0xE8A5, "https://docs.new"), ("Sheet", 0xE80A, "https://sheets.new"), ("Slides", 0xE8A1, "https://slides.new"), ("Drive", 0xE753, "https://drive.google.com/drive/recent") };

	internal override bool Titled => Size != "S";

	internal override FrameworkElement Build()
	{
		_shown = "?";
		return _host = new Grid();
	}

	// The drive Google's program makes is called "Google Drive". Only its first two levels are looked at, for two seconds at most.
	internal static Seen? Look()
	{
		foreach (DriveInfo d in DriveInfo.GetDrives())
		{
			try
			{
				if (d.DriveType is not (DriveType.Fixed or DriveType.Network or DriveType.Removable) || !d.IsReady || !d.VolumeLabel.Contains("Google Drive", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				return new Seen(d.Name, d.TotalFreeSpace, d.TotalSize, Latest(d.Name));
			}
			catch
			{
			}
		}
		return null;
	}

	internal static (string, string, DateTime)[] Latest(string root)
	{
		long until = Environment.TickCount64 + 2000;
		List<(string Name, string Path, DateTime When)> files = new List<(string, string, DateTime)>();
		EnumerationOptions quiet = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
		IEnumerable<string> Folders(string at) => new DirectoryInfo(at).EnumerateDirectories("*", quiet).Select(f => f.FullName);
		foreach (string at in Folders(root).Take(3).SelectMany(f => Folders(f).Take(60).Prepend(f)))
		{
			foreach (FileInfo f in new DirectoryInfo(at).EnumerateFiles("*", quiet).Take(500))
			{
				files.Add((Path.GetFileNameWithoutExtension(f.Name), f.FullName, f.LastWriteTime));
				if (Environment.TickCount64 > until)
				{
					break;
				}
			}
			if (Environment.TickCount64 > until)
			{
				break;
			}
		}
		return files.OrderByDescending(f => f.When).Take(6).ToArray();
	}

	internal override void Refresh()
	{
		if (Sample)
		{
			DateTime n = new DateTime(2026, 12, 27, 18, 30, 0);
			Show(new Seen("G:\\", 9L << 30, 15L << 30, new[] { ("Quarterly plan", "", n.AddMinutes(-20)), ("Invoices 2026", "", n.AddHours(-3)), ("Trip to Nafplio", "", n.AddDays(-1)), ("Photo list", "", n.AddDays(-2)), ("Notes for the talk", "", n.AddDays(-4)) }), n);
			return;
		}
		if (!_read)
		{
			Show(null, DateTime.Now);
		}
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		Task.Run(delegate
		{
			Seen? now = Look();
			ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				_read = true;
				Show(now, DateTime.Now);
			});
		});
	}

	private void Show(Seen? seen, DateTime now)
	{
		string key = seen == null ? "" : seen.Free / (1L << 28) + "|" + string.Join("|", seen.Last.Select(f => f.Path + f.Name + ListCard.Ago(f.When, now)));
		if (_host == null || key == _shown)
		{
			return;
		}
		_shown = key;
		_seen = seen;
		_host.Children.Clear();
		if (Size == "S")
		{
			UniformGrid four = new UniformGrid { Columns = 2, Margin = new Thickness(-3.0) };
			foreach ((string name, int glyph, string link) in New)
			{
				four.Children.Add(Tile(name, glyph, link));
			}
			_host.Children.Add(four);
			return;
		}
		Aside(seen == null ? "" : Space(seen.All - seen.Free) + " of " + Space(seen.All));
		DockPanel p = new DockPanel();
		UniformGrid row = new UniformGrid { Rows = 1, Margin = new Thickness(-3.0, -2.0, -3.0, 0.0), Height = Size == "L" ? 80.0 : seen == null ? Room.Height : Room.Height - 16.0 };
		foreach ((string name, int glyph, string link) in New)
		{
			row.Children.Add(Tile(name, glyph, link));
		}
		p.Children.Add(To(row, Dock.Top));
		_host.Children.Add(p);
		if (Size == "M")
		{
			p.Children.Add(seen == null ? new Grid() : new WidgetBar { Tone = Tone, Height = Tone.Seven ? 9.0 : 5.0, To = 1.0 - (double)seen.Free / Math.Max(1L, seen.All), VerticalAlignment = VerticalAlignment.Bottom });
			return;
		}
		if (seen == null || seen.Last.Length == 0)
		{
			p.Children.Add(Empty(0xE753, "Your latest files show here", "They come when Google Drive for desktop runs on this PC."));
			return;
		}
		p.Children.Add(Put(Rows(seen.Last.Take(6).Select(f => (UIElement)Press(Row(Glyph(0xE8A5, 14.0, Tone.Ink2), f.Name, "", ListCard.Ago(f.When, now)), f.Name, delegate
		{
			if (!Sample)
			{
				ShellLaunch.Run(delegate { AppLauncher.TryLaunch(f.Path, null, null, false, out _); });
			}
		})), 6), 0.0, 8.0));
	}

	private static string Space(long b) => (b / (double)(1L << 30)).ToString(b < 10L << 30 ? "0.#" : "0", CultureInfo.InvariantCulture) + " GB";

	private FrameworkElement Tile(string name, int glyph, string link) => Put(Chip(glyph, name, name == "Drive" ? "Open Google Drive" : "New " + name.ToLowerInvariant(), delegate
	{
		if (Sample)
		{
			return;
		}
		if (name == "Drive" && _seen != null)
		{
			string root = _seen.Root;
			ShellLaunch.Run(delegate { AppLauncher.TryLaunch(root, null, null, false, out _); });
			return;
		}
		Browsers.Open(Browsers.Find(Item.Get("browser")), link);
	}, below: true), 3.0, 3.0, 3.0, 3.0);

	internal override long Next(long now) => now + 300000;

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Open Google Drive in the browser", 0xE774, delegate { Browsers.Open(Browsers.Find(Item.Get("browser")), "https://drive.google.com/drive/my-drive"); }));
	}
}

// ===== sites: the places one opens every day, by their first letters. A link dropped on the card joins them.

internal sealed class SitesView : WidgetView
{
	internal static readonly (string Name, string Link)[] Known =
	{
		("Gmail", "https://mail.google.com/"), ("Calendar", "https://calendar.google.com/"), ("Google Drive", "https://drive.google.com/"), ("YouTube", "https://www.youtube.com/"), ("Notion", "https://www.notion.so/"),
		("Discord", "https://discord.com/app"), ("Slack", "https://app.slack.com/client"), ("GitHub", "https://github.com/"), ("Linear", "https://linear.app/"), ("WhatsApp", "https://web.whatsapp.com/"),
		("Messenger", "https://www.messenger.com/"), ("Instagram", "https://www.instagram.com/"), ("Reddit", "https://www.reddit.com/"), ("LinkedIn", "https://www.linkedin.com/"), ("Spotify", "https://open.spotify.com/"),
		("Figma", "https://www.figma.com/"), ("Canva", "https://www.canva.com/"), ("Outlook", "https://outlook.live.com/"), ("Claude", "https://claude.ai/"), ("ChatGPT", "https://chatgpt.com/")
	};

	private static readonly string[] First = { "Gmail", "Calendar", "Google Drive", "YouTube", "Notion", "Discord", "GitHub", "Claude" };

	private Grid? _host;

	private int Most => Size == "L" ? 16 : Size == "M" ? 8 : 4;

	// "name\tlink" on each line
	internal static List<(string Name, string Link)> Read(string? text) => text == null
		? Known.Where(k => First.Contains(k.Name)).OrderBy(k => Array.IndexOf(First, k.Name)).ToList()
		: text.Split('\n').Select(l => l.Split('\t')).Where(p => p.Length == 2 && p[1].StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(p[1], UriKind.Absolute, out _)).Select(p => (p[0], p[1])).ToList();

	private void Keep(List<(string Name, string Link)> list)
	{
		Item.Set["sites"] = string.Join("\n", list.Select(s => s.Name.Replace('\t', ' ').Replace('\n', ' ') + "\t" + s.Link));
		Changed?.Invoke();
		Refresh();
	}

	// Two letters that tell sites apart: the first ones of two words, the capitals inside one, or its first two.
	internal static string Letters(string name)
	{
		string[] words = name.Split(new[] { ' ', '.', '-' }, StringSplitOptions.RemoveEmptyEntries);
		if (words.Length == 0)
		{
			return "?";
		}
		if (words.Length > 1)
		{
			return char.ToUpperInvariant(words[0][0]).ToString() + char.ToUpperInvariant(words[1][0]);
		}
		char second = words[0].Skip(1).FirstOrDefault(char.IsUpper);
		return char.ToUpperInvariant(words[0][0]).ToString() + (second != default(char) ? second : words[0].Length > 1 ? char.ToLowerInvariant(words[0][1]) : "");
	}

	// A name and an address from what was typed or dropped.
	internal static (string Name, string Link)? From(string? text)
	{
		text = (text ?? "").Split('\n')[0].Trim();
		if (text.Length is 0 or > 2000)
		{
			return null;
		}
		if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
		{
			text = "https://" + text.Substring(7);
		}
		else if (!text.Contains("://"))
		{
			text = "https://" + text;
		}
		if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? u) || u.Scheme != "https" || !u.Host.Contains('.'))
		{
			return null;
		}
		string link = u.AbsoluteUri;
		(string Name, string Link) known = Known.FirstOrDefault(k => string.Equals(new Uri(k.Link).Host, u.Host, StringComparison.OrdinalIgnoreCase));
		if (known.Name != null && u.AbsolutePath.Length <= 1)
		{
			return known;
		}
		string[] parts = u.Host.Split('.');
		string core = parts.Length > 1 ? parts[^2] : parts[0];
		return (core.Length == 0 ? u.Host : char.ToUpperInvariant(core[0]) + core.Substring(1), link);
	}

	internal override FrameworkElement Build() => _host = new Grid();

	internal override void Refresh()
	{
		if (_host == null)
		{
			return;
		}
		_host.Children.Clear();
		(string Name, string Link)[] sites = Read(Item.Get("sites")).Take(Most).ToArray();
		(int across, int down) = AppsView.Places(Size, sites.Length);
		double side = Math.Floor(Math.Min(Size != "L" || down == 4 ? 44.0 : down == 3 ? 56.0 : 78.0, Room.Height / down - 20.0));
		UniformGrid g = new UniformGrid { Columns = across, Rows = down };
		HashSet<int> had = new HashSet<int>();
		foreach ((string name, string link) in sites)
		{
			// its colour comes from its name; the next free one when another site on the card has it already
			int colour = name.Sum(c => c) % Colours.Length;
			while (had.Count < Colours.Length && had.Contains(colour))
			{
				colour = (colour + 1) % Colours.Length;
			}
			had.Add(colour);
			TextBlock letters = Text(Letters(name), Math.Round(side * 0.38), Brushes.White, Strong, HorizontalAlignment.Center);
			letters.VerticalAlignment = VerticalAlignment.Center;
			Border plate = new Border { Width = side, Height = side, CornerRadius = new CornerRadius(Tone.Tiles ? 0.0 : Tone.Mac ? side * 0.26 : Tone.Inner), HorizontalAlignment = HorizontalAlignment.Center, Background = Tone.Tiles || Tone.Contrast ? Tone.Lift2 : Tone.Paint(WidgetTone.Hue(Colours[colour], false)), Child = letters };
			if (Tone.Contrast)
			{
				letters.Foreground = Tone.Ink;
			}
			StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			s.Children.Add(plate);
			s.Children.Add(Put(Text(name, Tone.Small, at: HorizontalAlignment.Center), 1.0, 3.0, 1.0));
			g.Children.Add(Press(s, "Open " + name, delegate
			{
				if (!Sample)
				{
					Browsers.Open(Browsers.Find(Item.Get("browser")), link);
				}
			}, Tone.Mac ? 12.0 : null));
		}
		_host.Children.Add(Put(g, -4.0, -4.0, -4.0, -4.0));
	}

	private static readonly WidgetHue[] Colours = { WidgetHue.Red, WidgetHue.Orange, WidgetHue.Green, WidgetHue.Blue, WidgetHue.Indigo, WidgetHue.Purple, WidgetHue.Pink, WidgetHue.Brown, WidgetHue.Grey };

	internal override bool Drops => true;

	internal override bool Takes(IDataObject data) => From(data.GetData(DataFormats.UnicodeText) as string) != null;

	internal override void Take(IDataObject data) => Add(From(data.GetData(DataFormats.UnicodeText) as string));

	private void Add((string Name, string Link)? site)
	{
		if (site is not { } s)
		{
			return;
		}
		List<(string Name, string Link)> list = Read(Item.Get("sites"));
		list.RemoveAll(x => x.Link == s.Link);
		if (list.Count >= Most)
		{
			list.RemoveAt(Most - 1);
		}
		list.Add(s);
		Keep(list);
	}

	internal override void Menu(ContextMenu m)
	{
		List<(string Name, string Link)> list = Read(Item.Get("sites"));
		m.Items.Add(TaskbarContextMenu.Leaf("Add a site\u2026", 0xE710, delegate
		{
			string? typed = TextPrompt.Show("The address of the site. A link can also be dropped on the card.", "", "Add a site");
			Add(From(typed));
		}));
		m.Items.Add(TaskbarContextMenu.Sub("Sites", 0xE774, Known.Select(k => (object)TaskbarContextMenu.Choice(k.Name, list.Any(x => x.Link == k.Link), delegate
		{
			List<(string Name, string Link)> now = Read(Item.Get("sites"));
			if (now.RemoveAll(x => x.Link == k.Link) == 0)
			{
				now.Add(k);
			}
			Keep(now);
		})).ToArray()));
		(string Name, string Link)[] own = list.Where(x => !Known.Contains(x)).ToArray();
		if (own.Length > 0)
		{
			m.Items.Add(TaskbarContextMenu.Sub("Take out", 0xE738, own.Select(o => (object)TaskbarContextMenu.Leaf(o.Name, delegate { Keep(Read(Item.Get("sites")).Where(x => x != o).ToList()); })).ToArray()));
		}
	}
}

// ===== focus timer: a stretch of work, then a rest. It goes on from the clock, so a restart or sleep loses nothing.

internal sealed class FocusTimerView : WidgetView
{
	internal static readonly (int Work, int Off)[] Lengths = { (25, 5), (50, 10), (90, 20), (15, 3) };

	private WidgetRing? _ring;

	private TextBlock? _says, _part;

	private Button? _go;

	private (int Work, int Off) Length => Lengths.FirstOrDefault(l => l.Work.ToString(CultureInfo.InvariantCulture) == Item.Get("work"), Lengths[0]);

	private bool Resting => Item.Get("part") == "rest";

	private int Whole => (Resting ? Length.Off : Length.Work) * 60;

	private long Until => long.TryParse(Item.Get("until"), out long t) ? t : 0L;

	private bool Runs => Until > 0L;

	// Seconds left: from the moment it ends while it runs, otherwise what was left at the pause.
	private int Left(DateTime now) => Sample ? 1122 : Runs ? (int)Math.Ceiling((new DateTime(Until, DateTimeKind.Utc) - now).TotalSeconds) : int.TryParse(Item.Get("left"), out int s) ? Math.Clamp(s, 1, Whole) : Whole;

	internal override FrameworkElement Build()
	{
		double w = Room.Width, h = Room.Height;
		_ring = new WidgetRing { Tone = Tone, Calm = true };
		HorizontalAlignment at = Size == "L" && !Tone.Tiles ? HorizontalAlignment.Center : HorizontalAlignment.Left;   // (on a tile everything stands at the left)
		_says = Text("", Tone.Normal, Tone.Ink2, at: at);
		_part = null;
		bool inside = Size == "S" && !Tone.Tiles && !(Tone.Seven && !Tone.Contrast);   // the button stands in the ring, under the time
		_go = Round(0xE768, Size == "S" ? 32.0 : 40.0, "Start", Toggle, Size == "S" ? 13.0 : 15.0, plain: inside);
		if (Size == "S")
		{
			if (!Tone.Tiles)
			{
				_ring.Width = _ring.Height = Math.Min(w, h);
			}
			if (Tone.Seven && !Tone.Contrast)
			{
				// (the gauge needs its own room: the button under it)
				_ring.Width = _ring.Height = h - 36.0;
				return new Grid { Children = { Put(_ring, down: VerticalAlignment.Top), Put(_go, down: VerticalAlignment.Bottom, across: HorizontalAlignment.Center) } };
			}
			if (inside)
			{
				_ring.Raise = Math.Round(_ring.Height * 0.08);
				return new Grid { Children = { _ring, Put(_go, 0.0, Math.Round(_ring.Height * 0.42), down: VerticalAlignment.Center, across: HorizontalAlignment.Center) } };
			}
			return new Grid { Children = { _ring, Put(_go, down: VerticalAlignment.Top, across: HorizontalAlignment.Left) } };   // (the cross of a tile comes at the right)
		}
		StackPanel keys = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = at, Children = { _go, Put(Round(0xE72C, 40.0, "From the start", Again), 8.0), Put(Round(0xE893, 40.0, "Next part", delegate { Turn(sound: false); }), 8.0) } };
		if (Size == "M")
		{
			_ring.Width = Tone.Tiles ? 140.0 : h;
			_part = Text("", Tone.Large, weight: Strong);
			StackPanel side = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20.0, 0.0, 0.0, 0.0), Children = { _part, _says, Put(keys, 0.0, 12.0) } };
			return new DockPanel { Children = { To(_ring, Dock.Left), side } };
		}
		return new DockPanel { Children = { To(keys, Dock.Bottom), To(Put(_says, 0.0, 12.0, 0.0, 14.0), Dock.Bottom), _ring } };
	}

	internal override void Refresh()
	{
		if (_ring == null)
		{
			return;
		}
		int left = Left(DateTime.UtcNow);
		if (left <= 0 && Runs)
		{
			Turn(sound: true);
			return;
		}
		_ring.InMiddle = left / 60 + ":" + (left % 60).ToString("00", CultureInfo.InvariantCulture);
		_ring.Label = Resting ? "Rest" : "Focus";
		if (_part != null)
		{
			_part.Text = _ring.Label;
			_ring.Label = "";
		}
		else if (_ring.Raise > 0.0)
		{
			_ring.Label = "";   // (the button has its place)
		}
		_ring.Share = 1.0 - (double)left / Whole;
		_ring.Colour = Resting ? Tone.Good : null;
		_ring.InvalidateVisual();
		int done = int.TryParse(Item.Get("done"), out int n) && Item.Get("day") == Today ? n : Sample ? 3 : 0;
		_says!.Text = Resting ? "Look away for a while" : done == 0 ? $"{Length.Work} minutes, then {Length.Off} of rest" : done == 1 ? "1 stretch today" : done + " stretches today";
		Show(_go!, Runs ? 0xE769 : 0xE768, Runs ? "Pause" : "Start");
	}

	private static string Today => DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

	private void Toggle()
	{
		if (Sample)
		{
			return;
		}
		int left = Left(DateTime.UtcNow);
		if (Runs)
		{
			Item.Set["left"] = left.ToString(CultureInfo.InvariantCulture);
			Item.Set.Remove("until");
		}
		else
		{
			Item.Set["until"] = DateTime.UtcNow.AddSeconds(left).Ticks.ToString(CultureInfo.InvariantCulture);
			Item.Set.Remove("left");
		}
		Kept();
	}

	private void Again()
	{
		if (!Sample)
		{
			Item.Set.Remove("until");
			Item.Set.Remove("left");
			Item.Set.Remove("part");
			Kept();
		}
	}

	// From work to rest, and back. A stretch that was finished is counted; the next part starts by itself.
	private void Turn(bool sound)
	{
		if (Sample)
		{
			return;
		}
		if (!Resting && sound)
		{
			int done = int.TryParse(Item.Get("done"), out int n) && Item.Get("day") == Today ? n : 0;
			Item.Set["done"] = (done + 1).ToString(CultureInfo.InvariantCulture);
			Item.Set["day"] = Today;
		}
		bool late = Runs && (DateTime.UtcNow - new DateTime(Until, DateTimeKind.Utc)).TotalMinutes > 5.0;
		if (Resting)
		{
			Item.Set.Remove("part");
		}
		else
		{
			Item.Set["part"] = "rest";
		}
		Item.Set.Remove("left");
		if (late || !Runs)
		{
			Item.Set.Remove("until");   // the PC was off or asleep when it ended: it waits for a press
		}
		else
		{
			Item.Set["until"] = DateTime.UtcNow.AddMinutes(Resting ? Length.Off : Length.Work).Ticks.ToString(CultureInfo.InvariantCulture);
		}
		if (sound && !late && !SettingsStore.ReadOnlyDiagnostics)
		{
			try
			{
				System.Media.SystemSounds.Asterisk.Play();
			}
			catch
			{
			}
		}
		Kept();
	}

	private void Kept()
	{
		Changed?.Invoke();
		Refresh();
		Owner?.Soon();
	}

	// Every second while it can be seen, otherwise when it ends.
	internal override long Next(long now) => !Runs ? long.MaxValue : Owner?.Seen() != false ? now + 1000 - DateTime.Now.Millisecond % 1000
		: now + (long)Math.Clamp((new DateTime(Until, DateTimeKind.Utc) - DateTime.UtcNow).TotalMilliseconds + 50.0, 50.0, 20000.0);

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Sub("Length", 0xE823, Lengths.Select(l => (object)TaskbarContextMenu.Choice($"{l.Work} minutes, {l.Off} of rest", l == Length, delegate
		{
			Item.Set["work"] = l.Work.ToString(CultureInfo.InvariantCulture);
			Again();
		})).ToArray()));
		m.Items.Add(TaskbarContextMenu.Leaf("From the start", 0xE72C, Again));
	}
}

// ===== world clock

internal sealed class WorldView : WidgetView
{
	internal static readonly (string City, string Zone)[] Cities =
	{
		("Athens", "GTB Standard Time"), ("London", "GMT Standard Time"), ("New York", "Eastern Standard Time"), ("Los Angeles", "Pacific Standard Time"), ("Chicago", "Central Standard Time"), ("Sao Paulo", "E. South America Standard Time"),
		("Paris", "Romance Standard Time"), ("Berlin", "W. Europe Standard Time"), ("Istanbul", "Turkey Standard Time"), ("Cairo", "Egypt Standard Time"), ("Nicosia", "GTB Standard Time"), ("Dubai", "Arabian Standard Time"), ("Mumbai", "India Standard Time"),
		("Bangkok", "SE Asia Standard Time"), ("Singapore", "Singapore Standard Time"), ("Hong Kong", "China Standard Time"), ("Seoul", "Korea Standard Time"), ("Tokyo", "Tokyo Standard Time"), ("Sydney", "AUS Eastern Standard Time"), ("Auckland", "New Zealand Standard Time")
	};

	private readonly List<(TextBlock? Time, TextBlock? Under, WidgetDial? Dial, string Zone)> _rows = new List<(TextBlock?, TextBlock?, WidgetDial?, string)>();

	// A Mac and Windows 7 show clocks with hands, four beside each other; the others show figures.
	private bool Hands => (Tone.Mac || Tone.Seven) && !Tone.Contrast;

	private int Most => Size == "L" ? 6 : Size == "M" ? Hands ? 4 : 3 : 1;

	internal override bool OnlyWhenSeen => true;

	private string[] Chosen => (Item.Get("cities") ?? "New York|London|Tokyo|Los Angeles|Dubai|Sydney").Split('|').Where(c => Cities.Any(k => k.City == c)).Take(Most).DefaultIfEmpty("London").ToArray();

	private static string ZoneOf(string city) => Cities.First(c => c.City == city).Zone;

	internal static DateTime There(DateTime utc, string zone)
	{
		try
		{
			return TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.FindSystemTimeZoneById(zone));
		}
		catch
		{
			return utc;
		}
	}

	// "+2 h" or "-7 h 30", and the day when it is not this one.
	internal static string Apart(DateTime here, DateTime there)
	{
		int minutes = (int)Math.Round((there - here).TotalMinutes);
		string t = minutes == 0 ? "Same time" : (minutes > 0 ? "+" : "\u2212") + Math.Abs(minutes) / 60 + (Math.Abs(minutes) % 60 == 0 ? " h" : " h " + Math.Abs(minutes) % 60);
		return there.Date == here.Date ? t : (there.Date > here.Date ? "Tomorrow, " : "Yesterday, ") + t;
	}

	internal override FrameworkElement Build()
	{
		_rows.Clear();
		string[] cities = Chosen;
		if (Size == "S")
		{
			string city = cities[0];
			if (Tone.Shape == WidgetShape.Dial)
			{
				WidgetDial alone = new WidgetDial { Tone = Tone, Says = city };
				_rows.Add((null, null, alone, ZoneOf(city)));
				return alone;
			}
			TextBlock under = Text("", Tone.Small + 1.0, Tone.Ink2);
			TextBlock name = Text(city, Tone.Tiles ? 15.0 : Tone.Normal, weight: Strong);
			if (!Hands)
			{
				TextBlock time = Figure("", Tone.Tiles ? 46.0 : 38.0);
				_rows.Add((time, under, null, ZoneOf(city)));
				return new StackPanel { VerticalAlignment = Tone.Tiles ? VerticalAlignment.Top : VerticalAlignment.Center, Margin = new Thickness(0.0, Tone.Tiles ? -3.0 : 0.0, 0.0, 0.0), Children = { Put(time, -2.0), Put(name, 0.0, 4.0), under } };
			}
			name.HorizontalAlignment = under.HorizontalAlignment = HorizontalAlignment.Center;
			WidgetDial one = new WidgetDial { Tone = Tone, Night = true };
			_rows.Add((null, under, one, ZoneOf(city)));
			return new DockPanel { Margin = new Thickness(-4.0), Children = { To(under, Dock.Bottom), To(Put(name, 0.0, 4.0), Dock.Bottom), one } };
		}
		if (Hands && Size == "M")
		{
			UniformGrid four = new UniformGrid { Rows = 1, Margin = new Thickness(-4.0, 0.0, -4.0, 0.0) };
			foreach (string city in cities)
			{
				TextBlock name = Text(city, Tone.Small + 1.0, weight: Strong, at: HorizontalAlignment.Center), under = Text("", Tone.Small, Tone.Ink2, at: HorizontalAlignment.Center);
				WidgetDial dial = new WidgetDial { Tone = Tone, Night = true, Width = Room.Width / 4.0 - 10.0, Height = Room.Width / 4.0 - 10.0 };
				four.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { dial, Put(name, 0.0, 7.0), under } });
				_rows.Add((null, under, dial, ZoneOf(city)));
			}
			return four;
		}
		int room = Size == "L" ? 6 : 3;
		return Rows(cities.Select(city =>
		{
			DockPanel d = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
			TextBlock time = Figure("", 24.0), under = Text("", Tone.Small, Tone.Ink2);
			time.VerticalAlignment = VerticalAlignment.Center;
			d.Children.Add(To(time, Dock.Right));
			WidgetDial? dial = Hands ? new WidgetDial { Tone = Tone, Night = true, Width = 42.0, Height = 42.0, Margin = new Thickness(0.0, 0.0, 12.0, 0.0) } : null;
			if (dial != null)
			{
				d.Children.Add(To(dial, Dock.Left));
			}
			d.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Text(city, Tone.Normal, weight: Strong), under } });
			_rows.Add((time, under, dial, ZoneOf(city)));
			return (UIElement)d;
		}), room);
	}

	internal override void Refresh()
	{
		DateTime utc = Sample ? new DateTime(2026, 12, 27, 16, 9, 0, DateTimeKind.Utc) : DateTime.UtcNow, here = Sample ? There(utc, "GTB Standard Time") : DateTime.Now;
		here = new DateTime(here.Year, here.Month, here.Day, here.Hour, here.Minute, 0);
		foreach ((TextBlock? time, TextBlock? under, WidgetDial? dial, string zone) in _rows)
		{
			DateTime there = There(utc, zone);
			there = new DateTime(there.Year, there.Month, there.Day, there.Hour, there.Minute, 0);
			if (time != null)
			{
				time.Text = there.ToString("t", Local);
			}
			if (under != null)
			{
				under.Text = Size == "M" && Hands && there.Date != here.Date ? (there.Date > here.Date ? "Tomorrow" : "Yesterday") : Apart(here, there);
			}
			if (dial != null)
			{
				dial.Time = there;
				dial.InvalidateVisual();
			}
		}
	}

	internal override long Next(long now) => NextMinute(now);

	internal override void Menu(ContextMenu m)
	{
		string[] now = Chosen;
		m.Items.Add(TaskbarContextMenu.Sub("Cities", 0xE707, Cities.OrderBy(c => c.City, StringComparer.Ordinal).Select(c => (object)TaskbarContextMenu.Choice(c.City, now.Contains(c.City), delegate
		{
			List<string> list = Chosen.ToList();
			int most = Most;
			if (!list.Remove(c.City))
			{
				while (list.Count >= most)
				{
					list.RemoveAt(list.Count - 1);
				}
				list.Add(c.City);
			}
			Item.Set["cities"] = string.Join("|", list);
			Changed?.Invoke();
			Owner?.Rebuild(Tone);
		})).ToArray()));
	}
}

// ===== the days left to a day

internal sealed class CountdownView : WidgetView
{
	private TextBlock? _number, _unit, _name, _date;

	internal static (string Name, DateTime Day) Next(string kind, DateTime today) => kind switch
	{
		"christmas" => ("Christmas", Yearly(today, 12, 25)),
		"summer" => ("Summer", Yearly(today, 6, 1)),
		"month" => ("End of the month", new DateTime(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month))),
		_ => ("New Year", Yearly(today, 1, 1))
	};

	private static DateTime Yearly(DateTime today, int month, int day)
	{
		DateTime d = new DateTime(today.Year, month, day);
		return d < today ? d.AddYears(1) : d;
	}

	private (string Name, DateTime Day) Goal(DateTime today) => Item.Get("day") is string s && DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d) ? (Item.Get("name") ?? "That day", d) : Next(Item.Get("kind") ?? "", today);

	private TextBlock? _weeks;

	internal override FrameworkElement Build()
	{
		HorizontalAlignment at = Tone.Tiles || Tone.Eleven ? HorizontalAlignment.Left : HorizontalAlignment.Center;
		double size = Size == "L" ? 128.0 : Size == "M" ? Math.Min(84.0, Room.Height - 30.0) : Math.Min(60.0, Room.Height - 48.0);
		_number = Figure("", size, at);
		_unit = Text("", Size == "L" ? Tone.Large : Tone.Normal, Tone.Ink2, at: at);
		_name = Text("", Size == "S" ? Tone.Normal + 1.0 : Tone.Large, Tone.Sign, Strong, at);
		_date = Text("", Tone.Normal, Tone.Ink2, at: at);
		_weeks = Text("", Tone.Normal, Tone.Ink2, at: at);
		if (Size == "M")
		{
			// the number at the left, what it is for beside it
			_name.HorizontalAlignment = _date.HorizontalAlignment = _weeks.HorizontalAlignment = HorizontalAlignment.Left;
			_name.Margin = new Thickness(0.0, 0.0, 0.0, 3.0);
			_date.TextWrapping = TextWrapping.Wrap;
			StackPanel side = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _name, _date, _weeks } };
			StackPanel left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Width = Math.Round(Room.Width * 0.46), Children = { _number, _unit } };
			return new DockPanel { Children = { To(left, Dock.Left), Put(side, 14.0) } };
		}
		StackPanel s = new StackPanel { VerticalAlignment = Tone.Tiles ? VerticalAlignment.Top : VerticalAlignment.Center, Children = { _name, _number, _unit } };
		if (at == HorizontalAlignment.Left)
		{
			_number.Margin = new Thickness(-size * 0.05, 0.0, 0.0, 0.0);
		}
		if (Size == "L")
		{
			s.Children.Add(Put(_date, 0.0, 16.0));
			s.Children.Add(_weeks);
		}
		return s;
	}

	internal override void Refresh()
	{
		DateTime today = Sample ? new DateTime(2026, 12, 3) : DateTime.Today;
		(string name, DateTime day) = Goal(today);
		int days = (day - today).Days, far = Math.Abs(days), weeks = far / 7;
		if (_name!.Text == name && _number!.Text == far.ToString(CultureInfo.InvariantCulture))
		{
			return;
		}
		if (_name.Text.Length == 0)
		{
			Fill();
		}
		else
		{
			Change(Fill);
		}

		void Fill()
		{
			_name.Text = name;
			_number!.Text = far.ToString(CultureInfo.InvariantCulture);
			_unit!.Text = days == 0 ? "today" : days < 0 ? (days == -1 ? "day ago" : "days ago") : days == 1 ? "day left" : "days left";
			_date!.Text = Cap(day.ToString("dddd d MMMM yyyy", Local));
			_weeks!.Text = weeks == 0 ? "" : (weeks == 1 ? "1 week" : weeks + " weeks") + (far % 7 == 0 ? "" : far % 7 == 1 ? " and 1 day" : " and " + far % 7 + " days");
		}
	}

	internal override long Next(long now) => now + Math.Max(1000L, (long)(DateTime.Today.AddDays(1.0) - DateTime.Now).TotalMilliseconds + 500L);

	internal override void Menu(ContextMenu m)
	{
		void Ready(string kind)
		{
			Item.Set.Remove("day");
			Item.Set["kind"] = kind;
			Changed?.Invoke();
			Refresh();
		}
		string now = Item.Get("day") != null ? "own" : Item.Get("kind") ?? "newyear";
		m.Items.Add(TaskbarContextMenu.Sub("Count down to", 0xE787,
			TaskbarContextMenu.Choice("New Year", now == "newyear", delegate { Ready("newyear"); }),
			TaskbarContextMenu.Choice("Christmas", now == "christmas", delegate { Ready("christmas"); }),
			TaskbarContextMenu.Choice("Summer", now == "summer", delegate { Ready("summer"); }),
			TaskbarContextMenu.Choice("The end of the month", now == "month", delegate { Ready("month"); }),
			TaskbarContextMenu.Choice("A day of your own\u2026", now == "own", Ask)));
	}

	private void Ask()
	{
		string sample = DateTime.Today.AddDays(30.0).ToString("d", Local);
		string? typed = TextPrompt.Show("The day, as " + sample + ", and after a comma what it is, if you like.", "", "Count down to");
		if (typed == null)
		{
			return;
		}
		string[] p = typed.Split(',', 2);
		if (DateTime.TryParse(p[0].Trim(), Local, DateTimeStyles.None, out DateTime d))
		{
			Item.Set["day"] = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
			Item.Set["name"] = p.Length > 1 && p[1].Trim().Length > 0 ? p[1].Trim() : "That day";
			Changed?.Invoke();
			Refresh();
		}
	}
}

// ===== batteries: the laptop's own and those of the headphones, mice and keyboards that tell Windows theirs

internal sealed class BatteryView : WidgetView
{
	internal readonly record struct Cell(string Name, int Percent, bool Charging, bool Own);

	private Grid? _host;

	private string _shown = "?";

	private bool _reading;

	internal override FrameworkElement Build()
	{
		_shown = "?";
		return _host = new Grid();
	}

	internal override void Refresh()
	{
		if (Sample)
		{
			Show(new[] { new Cell("This PC", 82, true, true), new Cell("Headphones", 64, false, false), new Cell("Mouse", 38, false, false), new Cell("Keyboard", 91, false, false) });
			return;
		}
		if (_reading)
		{
			return;
		}
		_reading = true;
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		Task.Run(async delegate
		{
			List<Cell> list = new List<Cell>();
			(bool present, int percent, bool charging, _) = PowerStatus.Read();
			if (present)
			{
				list.Add(new Cell("This PC", percent, charging, true));
			}
			try
			{
				const string level = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
				Windows.Devices.Enumeration.DeviceInformationCollection all = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(
					"System.Devices.ClassGuid:=\"{E0CBF06C-CD8B-4647-BB8A-263B43F0F974}\" AND System.Devices.Connected:=System.StructuredQueryType.Boolean#True", new[] { level }, Windows.Devices.Enumeration.DeviceInformationKind.Device);
				foreach (Windows.Devices.Enumeration.DeviceInformation d in all)
				{
					if (d.Properties.TryGetValue(level, out object? v) && v is byte p && p <= 100 && !string.IsNullOrWhiteSpace(d.Name) && !list.Any(c => c.Name == d.Name))
					{
						list.Add(new Cell(d.Name, p, false, false));
					}
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Widgets: batteries: " + ex.Message);
			}
			_ = ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				_reading = false;
				Show(list.ToArray());
			});
		});
	}

	private void Show(Cell[] cells)
	{
		string key = string.Join("|", cells);
		if (_host == null || key == _shown)
		{
			return;
		}
		_shown = key;
		_host.Children.Clear();
		if (cells.Length == 0)
		{
			_host.Children.Add(Empty(0xE83F, "No battery to show", Size == "S" ? "" : "Wireless devices come here when they tell Windows theirs."));
			return;
		}
		if (Size == "L")
		{
			int room = Math.Clamp(cells.Length, 4, 7);
			_host.Children.Add(Rows(cells.Select(c =>
			{
				TextBlock much = Even(Text(c.Percent + "%", Tone.Normal, weight: Strong));
				DockPanel top = new DockPanel { Children = { To(much, Dock.Right), Text(c.Name + (c.Charging ? ", charging" : ""), Tone.Normal, weight: Strong) } };
				StackPanel two = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { top, Put(new WidgetBar { Tone = Tone, Height = Tone.Seven ? 11.0 : Tone.Mac ? 6.0 : 4.0, To = c.Percent / 100.0, Ink = Colour(c) }, 0.0, 6.0) } };
				return (UIElement)new DockPanel { VerticalAlignment = VerticalAlignment.Center, Children = { To(Put(Glyph(SignOf(c), 20.0), 0.0, 0.0, 14.0), Dock.Left), two } };
			}), room));
			return;
		}
		int most = Size == "S" ? 1 : Tone.Tiles || Tone.Seven ? 3 : 4;
		Cell[] some = cells.Take(most).ToArray();
		// (one or two alone are not blown up over the whole card)
		UniformGrid g = new UniformGrid { Rows = 1, Columns = Size == "S" ? 1 : Math.Max(3, some.Length), Margin = new Thickness(Size == "S" ? 0.0 : -6.0, 0.0, Size == "S" ? 0.0 : -6.0, 0.0) };
		bool number = Tone.Tiles || Tone.Seven;
		if (Size == "S" && Tone.Eleven)
		{
			Name(some[0].Name);   // (its title row names it)
		}
		double side = Size == "S" ? Room.Height - (number ? 20.0 : Tone.Eleven ? 30.0 : 46.0) : Math.Min(Room.Height - (number ? 22.0 : 38.0), Room.Width / g.Columns);
		foreach (Cell c in some)
		{
			WidgetRing ring = new WidgetRing { Tone = Tone, Calm = true, Share = c.Percent / 100.0, Sign = SignOf(c), Colour = Colour(c), Height = side, Label = Tone.Tiles ? c.Name : "" };
			if (Tone.Tiles)
			{
				ring.Height = Math.Min(104.0, Room.Height);
				ring.VerticalAlignment = VerticalAlignment.Top;
				g.Children.Add(Size == "S" ? ring : Put(ring, 6.0, 0.0, 6.0));
				continue;
			}
			StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4.0, 0.0, 4.0, 0.0), Children = { ring } };
			if (!number)
			{
				TextBlock much = Text(c.Percent + "%", Size == "S" ? Tone.Large : Tone.Normal, weight: Strong);
				StackPanel line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0.0, 5.0, 0.0, 0.0), Children = { much } };
				if (c.Charging)
				{
					line.Children.Add(Put(Glyph(0xE945, 11.0, Tone.Good), 3.0));
				}
				s.Children.Add(line);
			}
			if (Size != "S" || !Tone.Eleven)
			{
				s.Children.Add(Put(Text(c.Name, Tone.Small, Tone.Ink2, at: HorizontalAlignment.Center), 0.0, number ? 5.0 : 0.0));
			}
			g.Children.Add(s);
		}
		_host.Children.Add(g);
	}

	private Brush? Colour(Cell c) => c.Charging ? Tone.Good : c.Percent <= 20 ? Tone.Hot : null;

	// What kind of thing it is, from its name.
	private static int SignOf(Cell c)
	{
		bool Has(params string[] words) => words.Any(w => c.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
		return c.Own ? 0xE7F8 : Has("head", "buds", "pods", "ear") ? 0xE7F6 : Has("mouse", "mx master", "trackball") ? 0xE962 : Has("keyb", "keys") ? 0xE92E : Has("pen", "stylus") ? 0xEDC6 : Has("controller", "gamepad", "dual") ? 0xE7FC : Has("phone") ? 0xE8EA : 0xE702;
	}

	internal override long Next(long now) => now + 120000;

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Power & sleep settings", 0xE945, delegate { (Application.Current as App)?.OpenPcSettings("power"); }));
	}
}
