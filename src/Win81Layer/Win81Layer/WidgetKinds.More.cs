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
			return scheme.Length > 0 && k?.GetValue("") is string { Length: > 0 };
		}
		catch
		{
			return false;
		}
	}

	internal static string Link(Service s, string text)
	{
		text = text.Trim();
		return text.Length == 0 || s.Ask.Length == 0 ? s.Home : s.Ask + Uri.EscapeDataString(text);
	}

	protected override string Says => "Ask " + Which.Name;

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
				if (!AppLauncher.TryLaunch(own, null, null, false, out string? error))
				{
					Logger.Log("Widgets: the assistant's program did not open: " + error);
				}
			});
			Written();
			return;
		}
		Send(link);
	}

	internal override FrameworkElement Build()
	{
		if (Size == "S")
		{
			return Bar();
		}
		DockPanel all = new DockPanel { Margin = new Thickness(16.0, 12.0, 16.0, 14.0), LastChildFill = false };
		FrameworkElement head = Head(Which.Name);
		DockPanel.SetDock(head, Dock.Top);
		all.Children.Add(head);
		FrameworkElement line = Field(42.0, Says);
		line.Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
		DockPanel.SetDock(line, Dock.Top);
		all.Children.Add(line);
		FrameworkElement places = Places(Which.Places.Select(p => (p.Link, p.Name, p.Glyph)));
		DockPanel.SetDock(places, Dock.Bottom);
		all.Children.Add(places);
		return all;
	}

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
			UniformGrid four = new UniformGrid { Columns = 2, Margin = new Thickness(13.0) };
			foreach ((string name, int glyph, string link) in New)
			{
				four.Children.Add(Tile(name, glyph, link, true));
			}
			_host.Children.Add(four);
			return;
		}
		DockPanel p = new DockPanel { Margin = new Thickness(16.0, 12.0, 16.0, 14.0) };
		DockPanel head = new DockPanel { Height = 24.0 };
		TextBlock room = Text(seen == null ? "" : Space(seen.All - seen.Free) + " of " + Space(seen.All), 12.0, Tone.Ink2);
		room.VerticalAlignment = VerticalAlignment.Center;
		room.Margin = new Thickness(0.0, 0.0, 26.0, 0.0);   // the card's cross comes there
		DockPanel.SetDock(room, Dock.Right);
		head.Children.Add(room);
		TextBlock title = Text("Google Drive", 13.0, Tone.Accent, FontWeights.SemiBold);
		title.VerticalAlignment = VerticalAlignment.Center;
		head.Children.Add(title);
		DockPanel.SetDock(head, Dock.Top);
		p.Children.Add(head);
		UniformGrid row = new UniformGrid { Rows = 1, Margin = new Thickness(-3.0, 8.0, -3.0, 0.0), Height = 74.0 };
		foreach ((string name, int glyph, string link) in New)
		{
			row.Children.Add(Tile(name, glyph, link, false));
		}
		DockPanel.SetDock(row, Dock.Top);
		p.Children.Add(row);
		if (Size == "M")
		{
			p.Children.Add(seen == null ? new Grid() : new WidgetBar { Tone = Tone, Height = 5.0, To = 1.0 - (double)seen.Free / Math.Max(1L, seen.All), VerticalAlignment = VerticalAlignment.Bottom });
			_host.Children.Add(p);
			return;
		}
		if (seen == null || seen.Last.Length == 0)
		{
			TextBlock none = Text("Your latest files show here when Google Drive for desktop runs on this PC.", 12.0, Tone.Ink2, at: HorizontalAlignment.Center);
			none.TextWrapping = TextWrapping.Wrap;
			none.VerticalAlignment = VerticalAlignment.Center;
			none.Margin = new Thickness(20.0, 0.0, 20.0, 0.0);
			p.Children.Add(none);
			_host.Children.Add(p);
			return;
		}
		UniformGrid files = new UniformGrid { Columns = 1, Rows = 6, Margin = new Thickness(0.0, 12.0, 0.0, 0.0) };
		foreach ((string name, string path, DateTime when) in seen.Last.Take(6))
		{
			DockPanel line = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
			TextBlock ago = Text(ListCard.Ago(when, now), 11.0, Tone.Ink2);
			ago.Margin = new Thickness(10.0, 1.0, 0.0, 0.0);
			DockPanel.SetDock(ago, Dock.Right);
			line.Children.Add(ago);
			line.Children.Add(Text(name, 12.5, weight: FontWeights.SemiBold));
			Border b = new Border { Background = Win81Layer.Look.HitOnly, Child = line, ToolTip = name };
			b.MouseLeftButtonUp += delegate
			{
				if (!Sample)
				{
					ShellLaunch.Run(delegate { AppLauncher.TryLaunch(path, null, null, false, out _); });
				}
			};
			files.Children.Add(b);
		}
		p.Children.Add(files);
		_host.Children.Add(p);
	}

	private static string Space(long b) => (b / (double)(1L << 30)).ToString(b < 10L << 30 ? "0.#" : "0", CultureInfo.InvariantCulture) + " GB";

	private Border Tile(string name, int glyph, string link, bool small)
	{
		StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		s.Children.Add(new TextBlock { Text = ((char)glyph).ToString(), FontFamily = Symbols, FontSize = small ? 18.0 : 19.0, Foreground = Tone.Accent, HorizontalAlignment = HorizontalAlignment.Center });
		TextBlock t = Text(name, 12.0, at: HorizontalAlignment.Center);
		t.Margin = new Thickness(0.0, 5.0, 0.0, 0.0);
		s.Children.Add(t);
		string says = name == "Drive" ? "Open Google Drive" : "New " + name.ToLowerInvariant();
		Border b = new Border { Background = Tone.Lift, CornerRadius = Win81Layer.Look.Round(12.0), Margin = new Thickness(3.0), Child = s, ToolTip = says };
		AutomationProperties.SetName(b, says);
		b.MouseEnter += delegate { b.Background = Tone.Lift2; };
		b.MouseLeave += delegate { b.Background = Tone.Lift; };
		b.MouseLeftButtonUp += delegate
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
		};
		return b;
	}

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

	private int Room => Size == "L" ? 16 : Size == "M" ? 8 : 4;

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
		int across = Size == "S" ? 2 : 4, down = Size == "L" ? 4 : 2;
		UniformGrid g = new UniformGrid { Columns = across, Rows = down, Margin = new Thickness(12.0, 12.0, 12.0, 8.0) };
		foreach ((string name, string link) in Read(Item.Get("sites")).Take(Room))
		{
			Grid round = new Grid { Width = 40.0, Height = 40.0, HorizontalAlignment = HorizontalAlignment.Center };
			System.Windows.Shapes.Rectangle plate = new System.Windows.Shapes.Rectangle { Fill = Tone.Lift2, RadiusX = Look.Premium ? 12.0 : 0.0, RadiusY = Look.Premium ? 12.0 : 0.0 };
			TextBlock letters = Text(Letters(name), 15.0, Tone.Ink, FontWeights.SemiBold, HorizontalAlignment.Center);
			letters.VerticalAlignment = VerticalAlignment.Center;
			round.Children.Add(plate);
			round.Children.Add(letters);
			StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			s.Children.Add(round);
			TextBlock t = Text(name, 11.0, Tone.Ink2, at: HorizontalAlignment.Center);
			t.Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
			s.Children.Add(t);
			Border b = new Border { Background = Look.HitOnly, Child = s, ToolTip = name };
			AutomationProperties.SetName(b, "Open " + name);
			b.MouseEnter += delegate { plate.Fill = Tone.Accent; letters.Foreground = Tone.IsDark ? Dark : Brushes.White; };
			b.MouseLeave += delegate { plate.Fill = Tone.Lift2; letters.Foreground = Tone.Ink; };
			b.MouseLeftButtonUp += delegate
			{
				if (!Sample)
				{
					Browsers.Open(Browsers.Find(Item.Get("browser")), link);
				}
			};
			g.Children.Add(b);
		}
		_host.Children.Add(g);
	}

	private static readonly Brush Dark = WidgetTone.B(Color.FromRgb(0x18, 0x14, 0x12));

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
		if (list.Count >= Room)
		{
			list.RemoveAt(Room - 1);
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

	private TextBlock? _says;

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
		_ring = new WidgetRing { Tone = Tone, Calm = true };
		_says = Text("", 12.5, Tone.Ink2, at: Size == "M" ? HorizontalAlignment.Left : HorizontalAlignment.Center);
		_go = Round(0xE768, Size == "S" ? 30.0 : 38.0, "Start", Toggle, Size == "S" ? 11.0 : 14.0);
		if (Size == "S")
		{
			Grid s = new Grid { Margin = new Thickness(13.0) };
			_ring.Margin = new Thickness(4.0, 0.0, 4.0, 0.0);
			s.Children.Add(_ring);
			_go.VerticalAlignment = VerticalAlignment.Bottom;
			_go.HorizontalAlignment = HorizontalAlignment.Right;
			s.Children.Add(_go);
			return s;
		}
		StackPanel keys = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = Size == "M" ? HorizontalAlignment.Left : HorizontalAlignment.Center, Margin = new Thickness(0.0, 12.0, 0.0, 0.0) };
		Button again = Round(0xE72C, 38.0, "From the start", Again, 13.0), next = Round(0xE893, 38.0, "Next part", delegate { Turn(sound: false); }, 13.0);
		again.Margin = next.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		keys.Children.Add(_go);
		keys.Children.Add(again);
		keys.Children.Add(next);
		if (Size == "M")
		{
			DockPanel m = new DockPanel { Margin = new Thickness(18.0, 16.0, 16.0, 16.0) };
			_ring.Width = 126.0;
			DockPanel.SetDock(_ring, Dock.Left);
			m.Children.Add(_ring);
			StackPanel side = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20.0, 0.0, 0.0, 0.0) };
			side.Children.Add(Text("Focus", 16.0, Tone.Ink, FontWeights.SemiBold));
			side.Children.Add(_says);
			side.Children.Add(keys);
			m.Children.Add(side);
			return m;
		}
		DockPanel l = new DockPanel { Margin = new Thickness(18.0, 18.0, 18.0, 18.0) };
		DockPanel.SetDock(keys, Dock.Bottom);
		l.Children.Add(keys);
		_says.Margin = new Thickness(0.0, 12.0, 0.0, 0.0);
		DockPanel.SetDock(_says, Dock.Bottom);
		l.Children.Add(_says);
		l.Children.Add(_ring);
		return l;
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
		_ring.Middle = left / 60 + ":" + (left % 60).ToString("00", CultureInfo.InvariantCulture);
		_ring.Label = Resting ? "rest" : "focus";
		_ring.Share = 1.0 - (double)left / Whole;
		_ring.InvalidateVisual();
		int done = int.TryParse(Item.Get("done"), out int n) && Item.Get("day") == Today ? n : Sample ? 3 : 0;
		_says!.Text = Resting ? "Look away for a while" : done == 0 ? $"{Length.Work} minutes, then {Length.Off} of rest" : done == 1 ? "1 stretch today" : done + " stretches today";
		Glyph(_go!, Runs ? 0xE769 : 0xE768);
		_go!.ToolTip = Runs ? "Pause" : "Start";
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

	private readonly List<(TextBlock Time, TextBlock Under, string Zone)> _rows = new List<(TextBlock, TextBlock, string)>();

	private WidgetDial? _dial;

	private string[] Chosen => (Item.Get("cities") ?? "New York|London|Tokyo|Los Angeles|Dubai|Sydney").Split('|').Where(c => Cities.Any(k => k.City == c)).Take(Size == "L" ? 6 : Size == "M" ? 3 : 1).DefaultIfEmpty("London").ToArray();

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
		_dial = null;
		string[] cities = Chosen;
		if (Size == "S")
		{
			DockPanel s = new DockPanel { Margin = new Thickness(13.0, 11.0, 13.0, 11.0) };
			TextBlock under = Text("", 11.0, Tone.Ink2, at: HorizontalAlignment.Center), name = Text(cities[0], 12.5, weight: FontWeights.SemiBold, at: HorizontalAlignment.Center);
			DockPanel.SetDock(under, Dock.Bottom);
			DockPanel.SetDock(name, Dock.Bottom);
			name.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
			s.Children.Add(under);
			s.Children.Add(name);
			s.Children.Add(_dial = new WidgetDial { Tone = Tone });
			_rows.Add((new TextBlock(), under, ZoneOf(cities[0])));
			return s;
		}
		UniformGrid g = new UniformGrid { Columns = 1, Rows = Size == "L" ? 6 : 3, Margin = new Thickness(18.0, 10.0, 18.0, 10.0) };
		foreach (string city in cities)
		{
			DockPanel d = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
			TextBlock time = Text("", 26.0), under = Text("", 11.0, Tone.Ink2);
			time.FontFamily = Semi;
			time.VerticalAlignment = VerticalAlignment.Center;
			DockPanel.SetDock(time, Dock.Right);
			d.Children.Add(time);
			StackPanel two = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			two.Children.Add(Text(city, 13.0, weight: FontWeights.SemiBold));
			two.Children.Add(under);
			d.Children.Add(two);
			g.Children.Add(d);
			_rows.Add((time, under, ZoneOf(city)));
		}
		return g;
	}

	internal override void Refresh()
	{
		DateTime utc = Sample ? new DateTime(2026, 12, 27, 16, 9, 0, DateTimeKind.Utc) : DateTime.UtcNow, here = Sample ? There(utc, "GTB Standard Time") : DateTime.Now;
		here = new DateTime(here.Year, here.Month, here.Day, here.Hour, here.Minute, 0);
		foreach ((TextBlock time, TextBlock under, string zone) in _rows)
		{
			DateTime there = There(utc, zone);
			there = new DateTime(there.Year, there.Month, there.Day, there.Hour, there.Minute, 0);
			time.Text = there.ToString("t", Local);
			under.Text = Apart(here, there);
			if (_dial != null)
			{
				_dial.Time = there;
				_dial.InvalidateVisual();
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
			int most = Size == "L" ? 6 : Size == "M" ? 3 : 1;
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

	internal override FrameworkElement Build()
	{
		bool large = Size != "S";
		_number = Text("", Size == "L" ? 128.0 : large ? 76.0 : 54.0, at: HorizontalAlignment.Center);
		_number.FontFamily = Thin;
		_number.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
		_number.LineHeight = _number.FontSize * 1.06;
		_unit = Text("", large ? 14.0 : 12.0, Tone.Ink2, at: HorizontalAlignment.Center);
		_name = Text("", large ? 16.0 : 13.0, Tone.Accent, FontWeights.SemiBold, HorizontalAlignment.Center);
		_date = Text("", 12.5, Tone.Ink2, at: HorizontalAlignment.Center);
		StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12.0, 0.0, 12.0, large ? 4.0 : 0.0) };
		s.Children.Add(_name);
		s.Children.Add(_number);
		s.Children.Add(_unit);
		if (Size == "L")
		{
			_date.Margin = new Thickness(0.0, 10.0, 0.0, 0.0);
			s.Children.Add(_date);
		}
		return s;
	}

	internal override void Refresh()
	{
		DateTime today = Sample ? new DateTime(2026, 12, 27) : DateTime.Today;
		(string name, DateTime day) = Goal(today);
		int days = (day - today).Days;
		_name!.Text = name;
		_number!.Text = Math.Abs(days).ToString(CultureInfo.InvariantCulture);
		_unit!.Text = days == 0 ? "today" : days < 0 ? (days == -1 ? "day ago" : "days ago") : days == 1 ? "day left" : "days left";
		_date!.Text = Cap(day.ToString("dddd d MMMM yyyy", Local));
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
			StackPanel none = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16.0) };
			none.Children.Add(new TextBlock { Text = "\uE83F", FontFamily = Symbols, FontSize = 24.0, Foreground = Tone.Accent, HorizontalAlignment = HorizontalAlignment.Center });
			TextBlock t = Text(Size == "S" ? "No battery to show" : "No battery to show. Wireless devices appear here when they tell Windows theirs.", 12.0, Tone.Ink2, at: HorizontalAlignment.Center);
			t.TextWrapping = TextWrapping.Wrap;
			t.Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
			none.Children.Add(t);
			_host.Children.Add(none);
			return;
		}
		int most = Size == "S" ? 1 : Size == "M" ? 3 : 4;
		Cell[] some = cells.Take(most).ToArray();
		UniformGrid g = new UniformGrid { Margin = new Thickness(Size == "M" ? 10.0 : 14.0), Rows = Size == "L" && some.Length > 1 ? 2 : 1 };
		foreach (Cell c in some)
		{
			DockPanel d = new DockPanel { Margin = new Thickness(6.0, 4.0, 6.0, 2.0) };
			TextBlock name = Text(c.Name, 12.0, Tone.Ink2, at: HorizontalAlignment.Center);
			name.Margin = new Thickness(0.0, 7.0, 0.0, 0.0);
			DockPanel.SetDock(name, Dock.Bottom);
			d.Children.Add(name);
			d.Children.Add(new CellRing { Tone = Tone, Cell = c });
			g.Children.Add(d);
		}
		_host.Children.Add(g);
	}

	private sealed class CellRing : FrameworkElement
	{
		internal WidgetTone Tone = WidgetTone.Dark;

		internal Cell Cell;

		private static readonly Brush Low = WidgetTone.B(Color.FromRgb(0xE0, 0x6C, 0x55)), Good = WidgetTone.B(Color.FromRgb(0x7F, 0xB0, 0x7A));

		protected override void OnRender(DrawingContext dc)
		{
			double side = Math.Min(ActualWidth, ActualHeight), thick = Math.Max(4.0, side * 0.09), r = side / 2.0 - thick / 2.0;
			if (r < 6.0)
			{
				return;
			}
			Point c = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
			dc.DrawEllipse(null, new Pen(Tone.Track, thick), c, r, r);
			Brush ink = Cell.Charging ? Good : Cell.Percent <= 20 ? Low : Tone.Accent;
			double share = Math.Min(0.9999, Cell.Percent / 100.0), a = share * 2.0 * Math.PI;
			StreamGeometry g = new StreamGeometry();
			using (StreamGeometryContext s = g.Open())
			{
				s.BeginFigure(new Point(c.X, c.Y - r), false, false);
				s.ArcTo(new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new Size(r, r), 0.0, share > 0.5, SweepDirection.Clockwise, true, true);
			}
			g.Freeze();
			dc.DrawGeometry(null, new Pen(ink, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
			FormattedText n = new FormattedText(Cell.Percent.ToString(CultureInfo.InvariantCulture) + "%", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), side * 0.23, Tone.Ink, 1.0);
			dc.DrawText(n, new Point(c.X - n.Width / 2.0, c.Y - n.Height / 2.0));
			if (Cell.Charging)
			{
				FormattedText b = new FormattedText("\uE945", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe MDL2 Assets"), side * 0.14, Good, 1.0);
				dc.DrawText(b, new Point(c.X - b.Width / 2.0, c.Y + r * 0.42));
			}
		}
	}

	internal override long Next(long now) => now + 120000;

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Power & sleep settings", 0xE945, delegate { (Application.Current as App)?.OpenPcSettings("power"); }));
	}
}
