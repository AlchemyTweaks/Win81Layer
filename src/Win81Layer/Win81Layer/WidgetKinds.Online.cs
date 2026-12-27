#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace Win81Layer;

// Cards that bring something from outside: GitHub, Linear, what apps like Slack have told Windows, and a map.

// One line of such a card. Link: a web address, or an app's own name in Windows.
internal sealed record WidgetLine(string Title, string Under, string? Link, string? Color = null, DateTime? When = null);

// What a card shows. Says: a sentence instead of lines, with more under it and a button that opens something; Connect: with a
// button to connect.
internal sealed record WidgetLines(WidgetLine[] Lines, int Count, string? Says = null, bool Connect = false, string More = "", string? Button = null, string? Link = null)
{
	internal static WidgetLines Say(string text, string more, string button, string link) => new WidgetLines(Array.Empty<WidgetLine>(), 0, text, false, more, button, link);

	internal static WidgetLines Say(string text, bool connect = false) => new WidgetLines(Array.Empty<WidgetLine>(), 0, text, connect);
}

// Keys the user has pasted, each in a file only this Windows user can read (DPAPI). They go to their own service, nowhere else.
internal static class WidgetKeys
{
	private static string PathOf(string service) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "keys", service + ".bin");

	internal static string? Get(string service)
	{
		try
		{
			string path = PathOf(service);
			return SettingsStore.ReadOnlyDiagnostics || !File.Exists(path) ? null : Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: key for " + service + " not read: " + ex.GetType().Name);
			return null;
		}
	}

	internal static void Set(string service, string? key)
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		string path = PathOf(service);
		if (string.IsNullOrWhiteSpace(key))
		{
			File.Delete(path);
			return;
		}
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllBytes(path, ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser));
	}
}

// What each service said last, shared by its cards.
internal static class WidgetFeeds
{
	private sealed class Feed
	{
		internal WidgetLines? Known;

		internal long Asked = long.MinValue / 2;

		internal bool Busy;
	}

	private static readonly Dictionary<string, Feed> All = new Dictionary<string, Feed>(StringComparer.Ordinal);

	private static readonly HttpClient Http = Client();

	private static HttpClient Client()
	{
		HttpClient h = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };
		h.DefaultRequestHeaders.UserAgent.ParseAdd("Win81LayerWidgets/1.0 (Windows desktop)");
		return h;
	}

	// What is known now; asks again when it is older than that, and tells the cards when the answer is there.
	internal static WidgetLines? For(string kind, long every, Func<Task<WidgetLines>> ask)
	{
		if (!All.TryGetValue(kind, out Feed? f))
		{
			All[kind] = f = new Feed();
		}
		if (!SettingsStore.ReadOnlyDiagnostics && !f.Busy && Environment.TickCount64 - f.Asked > every)
		{
			f.Busy = true;
			Ask(kind, f, every, ask);
		}
		return f.Known;
	}

	private static async void Ask(string kind, Feed f, long every, Func<Task<WidgetLines>> ask)
	{
		bool got = false;
		try
		{
			f.Known = await Task.Run(ask);
			got = true;
		}
		catch (Exception ex)
		{
			// (never the text of an answer or a key: only what kind of failure it was)
			Logger.Log($"Widgets: {kind}: {ex.GetType().Name}{(ex is HttpRequestException { StatusCode: { } code } ? " " + (int)code : "")}");
			f.Known ??= WidgetLines.Say("No answer. The next try is in two minutes.");
		}
		finally
		{
			f.Busy = false;
			f.Asked = Environment.TickCount64 - (got ? 0L : Math.Max(0L, every - 120000L));
		}
		if (All.TryGetValue(kind, out Feed? now) && ReferenceEquals(now, f))
		{
			Widgets.Refresh(kind);
		}
	}

	internal static void Forget(string kind)
	{
		All.Remove(kind);
		Widgets.Refresh(kind);
	}

	// One question to a GraphQL service. A key that is refused gives null.
	internal static async Task<string?> Graph(string address, string scheme, string key, string query)
	{
		using HttpRequestMessage m = new HttpRequestMessage(HttpMethod.Post, address) { Content = new StringContent(JsonSerializer.Serialize(new { query }), Encoding.UTF8, "application/json") };
		m.Headers.TryAddWithoutValidation("Authorization", scheme + key);
		using HttpResponseMessage r = await Http.SendAsync(m).ConfigureAwait(false);
		if (r.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.BadRequest)
		{
			return null;
		}
		r.EnsureSuccessStatusCode();
		return await r.Content.ReadAsStringAsync().ConfigureAwait(false);
	}

	internal static async Task<byte[]> Bytes(string address)
	{
		using HttpResponseMessage r = await Http.GetAsync(address).ConfigureAwait(false);
		r.EnsureSuccessStatusCode();
		return await r.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
	}

	internal static void Open(string? link)
	{
		if (string.IsNullOrEmpty(link))
		{
			return;
		}
		// Only web addresses, and apps by their name in Windows: nothing that comes from outside is run as a path.
		string? what = link.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(link, UriKind.Absolute, out Uri? web) ? web.AbsoluteUri
			: link.StartsWith("app:", StringComparison.Ordinal) ? "shell:AppsFolder\\" + link.Substring(4) : link == "ms-settings:notifications" ? link : null;
		if (what != null)
		{
			ShellLaunch.Run(delegate
			{
				if (!AppLauncher.TryLaunch(what, null, null, false, out string? error))
				{
					Logger.Log("Widgets: not opened: " + error);
				}
			});
		}
	}
}

// The frame of these cards: a sign, a name and a number, and the lines under them.
internal abstract class ListCard : WidgetView
{
	private Grid? _host;

	private string _shown = "";

	protected abstract string Title { get; }

	protected abstract int Sign { get; }

	// Null: not known yet.
	protected abstract WidgetLines? Read();

	protected abstract WidgetLines Pretend();

	protected abstract string? Home { get; }

	protected virtual string Unit => "";

	protected virtual void Connect()
	{
	}

	internal override FrameworkElement Build()
	{
		_shown = "";
		return _host = new Grid();
	}

	internal override void Refresh()
	{
		if (_host == null)
		{
			return;
		}
		WidgetLines all = (Sample ? Pretend() : Read()) ?? WidgetLines.Say("Looking for what is new");
		DateTime now = Sample ? new DateTime(2026, 12, 27, 18, 30, 0) : DateTime.Now;
		string key = all.Count + "|" + all.Says + "|" + all.More + "|" + all.Button + "|" + string.Join("\n", all.Lines.Select(l => l.Title + "\t" + l.Under + "\t" + l.Link + "\t" + l.Color + "\t" + Ago(l.When, now)));
		if (key == _shown)
		{
			return;
		}
		_shown = key;
		_host.Children.Clear();
		_host.Children.Add(all.Says != null && all.Lines.Length == 0 ? Message(all) : Size == "S" ? Small(all, now) : List(all, now));
	}

	internal static string Ago(DateTime? when, DateTime now)
	{
		if (when is not DateTime w)
		{
			return "";
		}
		TimeSpan t = now - w;
		return t.TotalMinutes < 1.0 ? "now" : t.TotalHours < 1.0 ? (int)t.TotalMinutes + " min" : t.TotalDays < 1.0 ? (int)t.TotalHours + " h" : (int)t.TotalDays + " d";
	}

	private TextBlock Icon(double size) => new TextBlock { Text = ((char)Sign).ToString(), FontFamily = Symbols, FontSize = size, Foreground = Tone.Accent, VerticalAlignment = VerticalAlignment.Center };

	private FrameworkElement Click(FrameworkElement inner, string? link, string? tip = null)
	{
		Border b = new Border { Background = Look.HitOnly, Child = inner, ToolTip = tip };
		b.MouseLeftButtonUp += delegate
		{
			if (!Sample)
			{
				WidgetFeeds.Open(link ?? Home);
			}
		};
		return b;
	}

	private FrameworkElement Message(WidgetLines all)
	{
		StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14.0) };
		TextBlock sign = Icon(Size == "S" ? 22.0 : 26.0), says = Text(all.Says!, Size == "S" ? 11.5 : 12.5, Tone.Ink2, at: HorizontalAlignment.Center);
		sign.HorizontalAlignment = HorizontalAlignment.Center;
		says.TextWrapping = TextWrapping.Wrap;
		says.Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
		s.Children.Add(sign);
		s.Children.Add(says);
		if (all.Button != null)
		{
			says.FontSize = 13.0;
			says.FontWeight = FontWeights.SemiBold;
			says.Foreground = Tone.Ink;
			says.TextAlignment = TextAlignment.Center;
		}
		if (all.More.Length > 0)
		{
			TextBlock more = Text(all.More, Size == "S" ? 11.0 : 12.0, Tone.Ink2, at: HorizontalAlignment.Center);
			more.TextWrapping = TextWrapping.Wrap;
			more.TextAlignment = TextAlignment.Center;
			more.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
			s.Children.Add(more);
		}
		if (all.Connect || (all.Button != null && Size != "S"))   // (the small card opens it wherever it is clicked)
		{
			Border b = new Border { Background = Tone.Lift2, CornerRadius = new CornerRadius(Look.Premium ? 13.0 : 0.0), Padding = new Thickness(14.0, 4.0, 14.0, 5.0), Margin = new Thickness(0.0, 10.0, 0.0, 0.0), HorizontalAlignment = HorizontalAlignment.Center, Cursor = Cursors.Hand, Child = Text(all.Button ?? "Connect", 12.5, weight: FontWeights.SemiBold) };
			b.MouseLeftButtonUp += delegate(object _, MouseButtonEventArgs e)
			{
				e.Handled = true;
				if (!Sample && all.Button != null)
				{
					WidgetFeeds.Open(all.Link);
				}
				else if (!Sample)
				{
					Connect();
				}
			};
			s.Children.Add(b);
			return s;
		}
		return Click(s, all.Link);
	}

	private FrameworkElement Small(WidgetLines all, DateTime now)
	{
		DockPanel p = new DockPanel { Margin = new Thickness(16.0, 12.0, 14.0, 13.0), LastChildFill = false };
		DockPanel head = new DockPanel();
		TextBlock count = Text(all.Count.ToString(CultureInfo.InvariantCulture), 34.0), sign = Icon(19.0);
		count.FontFamily = Thin;
		DockPanel.SetDock(sign, Dock.Right);
		head.Children.Add(sign);
		head.Children.Add(count);
		DockPanel.SetDock(head, Dock.Top);
		p.Children.Add(head);
		WidgetLine l = all.Lines[0];
		StackPanel low = new StackPanel();
		TextBlock title = Text(l.Title, 12.5, weight: FontWeights.SemiBold);
		title.TextWrapping = TextWrapping.Wrap;
		title.MaxHeight = 34.0;
		low.Children.Add(title);
		low.Children.Add(Text(l.Under, 11.5, Tone.Ink2));
		DockPanel.SetDock(low, Dock.Bottom);
		p.Children.Add(low);
		return Click(p, all.Count == 1 ? l.Link : null, l.Title);
	}

	private FrameworkElement List(WidgetLines all, DateTime now)
	{
		DockPanel p = new DockPanel { Margin = new Thickness(16.0, 12.0, 16.0, 10.0) };
		DockPanel head = new DockPanel { Margin = new Thickness(0.0, 0.0, 0.0, 4.0) };
		TextBlock sign = Icon(14.0), name = Text(Title, 13.0, Tone.Accent, FontWeights.SemiBold), count = Text(all.Count + Unit, 12.0, Tone.Ink2);
		sign.Margin = new Thickness(0.0, 1.0, 8.0, 0.0);
		count.VerticalAlignment = VerticalAlignment.Center;
		count.Margin = new Thickness(0.0, 0.0, 26.0, 0.0);   // the card's cross comes there
		DockPanel.SetDock(sign, Dock.Left);
		DockPanel.SetDock(count, Dock.Right);
		head.Children.Add(sign);
		head.Children.Add(count);
		head.Children.Add(name);
		FrameworkElement top = Click(head, null);
		DockPanel.SetDock(top, Dock.Top);
		p.Children.Add(top);
		int room = Size == "L" ? 7 : 3;
		System.Windows.Controls.Primitives.UniformGrid rows = new System.Windows.Controls.Primitives.UniformGrid { Columns = 1, Rows = room };
		foreach (WidgetLine l in all.Lines.Take(room))
		{
			rows.Children.Add(Click(Row(l, now), l.Link, l.Title));
		}
		p.Children.Add(rows);
		return p;
	}

	private FrameworkElement Row(WidgetLine l, DateTime now)
	{
		DockPanel d = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
		System.Windows.Shapes.Ellipse dot = new System.Windows.Shapes.Ellipse { Width = 7.0, Height = 7.0, Fill = ColorOf(l.Color) ?? Tone.Accent, Margin = new Thickness(0.0, 0.0, 10.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
		DockPanel.SetDock(dot, Dock.Left);
		d.Children.Add(dot);
		string ago = Ago(l.When, now);
		if (ago.Length > 0)
		{
			TextBlock t = Text(ago, 11.0, Tone.Ink2);
			t.Margin = new Thickness(10.0, 1.0, 0.0, 0.0);
			DockPanel.SetDock(t, Dock.Right);
			d.Children.Add(t);
		}
		StackPanel two = new StackPanel();
		two.Children.Add(Text(l.Title, 12.5, weight: FontWeights.SemiBold));
		if (l.Under.Length > 0)
		{
			two.Children.Add(Text(l.Under, 11.0, Tone.Ink2));
		}
		d.Children.Add(two);
		return d;
	}

	private static Brush? ColorOf(string? color)
	{
		try
		{
			return color is { Length: 7 } && color[0] == '#' ? WidgetTone.B((Color)ColorConverter.ConvertFromString(color)) : null;
		}
		catch
		{
			return null;
		}
	}

	internal override long Next(long now) => now + 60000;

	// The key of a service: asked for, kept, or taken away.
	protected void AskKey(string service, string kind, string where)
	{
		string? key = TextPrompt.Show($"Paste a key of your own from {service} ({where}). It is kept encrypted on this PC and goes only to {service}.", "", service, secret: true);
		if (string.IsNullOrWhiteSpace(key))
		{
			return;
		}
		try
		{
			WidgetKeys.Set(kind, key);
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: key for " + kind + " not kept: " + ex.GetType().Name);
		}
		WidgetFeeds.Forget(kind);
	}

	protected void KeyMenu(ContextMenu m, string service, string kind, string page)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Connect with a key", 0xE8D7, Connect));
		m.Items.Add(TaskbarContextMenu.Leaf("Get a key from " + service, 0xE8A7, delegate { WidgetFeeds.Open(page); }));
		if (WidgetKeys.Get(kind) != null)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Forget the key", 0xE74D, delegate
			{
				WidgetKeys.Set(kind, null);
				WidgetFeeds.Forget(kind);
			}));
		}
	}
}

// ===== GitHub

internal sealed class GitHubView : ListCard
{
	private const string Kind = "github", Fields = "issueCount nodes{... on PullRequest{title url number updatedAt repository{name}} ... on Issue{title url number updatedAt repository{name}}}";

	private static readonly string Query = "{asked:search(first:10,type:ISSUE,query:\"is:open is:pr review-requested:@me archived:false sort:updated\"){" + Fields + "} "
		+ "mine:search(first:10,type:ISSUE,query:\"is:open is:pr author:@me archived:false sort:updated\"){" + Fields + "} "
		+ "given:search(first:10,type:ISSUE,query:\"is:open is:issue assignee:@me archived:false sort:updated\"){" + Fields + "}}";

	protected override string Title => "GitHub";

	protected override int Sign => 0xE943;

	protected override string Home => "https://github.com/notifications";

	protected override WidgetLines? Read() => WidgetFeeds.For(Kind, 300000, Ask);

	// With the user's own key, or through GitHub's own program when that is signed in: then no key is needed or seen.
	private static async Task<WidgetLines> Ask()
	{
		string? key = WidgetKeys.Get(Kind);
		string? json = key != null ? await WidgetFeeds.Graph("https://api.github.com/graphql", "Bearer ", key, Query).ConfigureAwait(false) : await Tool().ConfigureAwait(false);
		return json == null ? WidgetLines.Say(key != null ? "GitHub does not take this key." : "Your reviews, issues and pull requests.", connect: true) : Parse(json);
	}

	private static async Task<string?> Tool()
	{
		string? gh = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GitHub CLI"))
			.Where(d => Path.IsPathFullyQualified(d.Trim('"'))).Select(d => Path.Combine(d.Trim('"'), "gh.exe")).FirstOrDefault(File.Exists);
		if (gh == null)
		{
			return null;
		}
		ProcessStartInfo i = new ProcessStartInfo(gh) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = Environment.SystemDirectory };
		foreach (string a in new[] { "api", "graphql", "-f", "query=" + Query })
		{
			i.ArgumentList.Add(a);
		}
		i.Environment["GH_PROMPT_DISABLED"] = "1";
		i.Environment["GH_NO_UPDATE_NOTIFIER"] = "1";
		using Process p = Process.Start(i)!;
		Task<string> says = p.StandardOutput.ReadToEndAsync(), errors = p.StandardError.ReadToEndAsync();
		using System.Threading.CancellationTokenSource late = new System.Threading.CancellationTokenSource(25000);
		try
		{
			await p.WaitForExitAsync(late.Token).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			p.Kill();   // (this one process, by its handle)
			throw new TimeoutException();
		}
		string answer = await says.ConfigureAwait(false);
		bool out_ = (await errors.ConfigureAwait(false)).Contains("auth login", StringComparison.OrdinalIgnoreCase);
		return p.ExitCode == 0 ? answer : out_ || p.ExitCode == 4 ? null : throw new IOException();
	}

	internal static WidgetLines Parse(string json)
	{
		using JsonDocument d = JsonDocument.Parse(json);
		if (!d.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object)
		{
			throw new InvalidDataException();
		}
		List<WidgetLine> lines = new List<WidgetLine>();
		int count = 0;
		foreach ((string part, string says, string color) in new[] { ("asked", "Your review", "#E8A33D"), ("given", "Assigned to you", "#6FBF73"), ("mine", "Your pull request", "#A98BE0") })
		{
			if (!data.TryGetProperty(part, out JsonElement found) || found.ValueKind != JsonValueKind.Object)
			{
				continue;
			}
			count += found.GetProperty("issueCount").GetInt32();
			foreach (JsonElement n in found.GetProperty("nodes").EnumerateArray())
			{
				if (n.ValueKind == JsonValueKind.Object && n.TryGetProperty("title", out JsonElement title))
				{
					lines.Add(new WidgetLine(title.GetString() ?? "", $"{says} · {n.GetProperty("repository").GetProperty("name").GetString()} #{n.GetProperty("number").GetInt32()}", n.GetProperty("url").GetString(), color, n.GetProperty("updatedAt").GetDateTime().ToLocalTime()));
				}
			}
		}
		return lines.Count == 0 ? WidgetLines.Say("Nothing waits for you on GitHub.") : new WidgetLines(lines.ToArray(), count);
	}

	protected override WidgetLines Pretend() => new WidgetLines(new[]
	{
		new WidgetLine("Faster start on slow disks", "Your review · launcher #128", null, "#E8A33D", new DateTime(2026, 12, 27, 17, 48, 0)),
		new WidgetLine("Colours of the menus in light mode", "Your review · launcher #126", null, "#E8A33D", new DateTime(2026, 12, 27, 12, 10, 0)),
		new WidgetLine("Clock shows the wrong day", "Assigned to you · widgets #41", null, "#6FBF73", new DateTime(2026, 12, 26, 15, 0, 0)),
		new WidgetLine("Add a card for the weather", "Your pull request · widgets #39", null, "#A98BE0", new DateTime(2026, 12, 25, 9, 0, 0)),
		new WidgetLine("Write down how pins are kept", "Your pull request · docs #12", null, "#A98BE0", new DateTime(2026, 12, 22, 9, 0, 0))
	}, 5);

	protected override void Connect() => AskKey("GitHub", Kind, "Settings, Developer settings, Personal access tokens");

	internal override void Menu(ContextMenu m) => KeyMenu(m, "GitHub", Kind, "https://github.com/settings/tokens");
}

// ===== Linear

internal sealed class LinearView : ListCard
{
	private const string Kind = "linear";

	private const string Query = "{viewer{assignedIssues(first:30,orderBy:updatedAt,filter:{state:{type:{nin:[\"completed\",\"canceled\"]}}}){nodes{identifier title url priority updatedAt state{name type color}}}}}";

	protected override string Title => "Linear";

	protected override int Sign => 0xE9D5;

	protected override string Home => "https://linear.app/my-issues/assigned";

	protected override WidgetLines? Read() => WidgetFeeds.For(Kind, 300000, Ask);

	private static async Task<WidgetLines> Ask()
	{
		string? key = WidgetKeys.Get(Kind);
		string? json = key == null ? null : await WidgetFeeds.Graph("https://api.linear.app/graphql", "", key, Query).ConfigureAwait(false);
		return json == null ? WidgetLines.Say(key == null ? "The issues assigned to you." : "Linear does not take this key.", connect: true) : Parse(json);
	}

	// What is being worked on first, then by priority (1 is urgent, 0 is none).
	internal static WidgetLines Parse(string json)
	{
		using JsonDocument d = JsonDocument.Parse(json);
		if (!d.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object)
		{
			throw new InvalidDataException();
		}
		WidgetLine[] lines = data.GetProperty("viewer").GetProperty("assignedIssues").GetProperty("nodes").EnumerateArray()
			.Select(n => (Node: n, State: n.GetProperty("state"), Priority: n.TryGetProperty("priority", out JsonElement p) && p.ValueKind == JsonValueKind.Number ? (int)p.GetDouble() : 0))
			.OrderBy(x => x.State.GetProperty("type").GetString() == "started" ? 0 : 1).ThenBy(x => x.Priority == 0 ? 9 : x.Priority)
			.Select(x => new WidgetLine(x.Node.GetProperty("title").GetString() ?? "", $"{x.Node.GetProperty("identifier").GetString()} · {x.State.GetProperty("name").GetString()}{(x.Priority == 1 ? " · Urgent" : "")}",
				x.Node.GetProperty("url").GetString(), x.State.GetProperty("color").GetString(), x.Node.GetProperty("updatedAt").GetDateTime().ToLocalTime())).ToArray();
		return lines.Length == 0 ? WidgetLines.Say("No open issues are assigned to you.") : new WidgetLines(lines, lines.Length);
	}

	protected override WidgetLines Pretend() => new WidgetLines(new[]
	{
		new WidgetLine("Settings page opens slowly", "APP-214 · In Progress · Urgent", null, "#E8A33D", new DateTime(2026, 12, 27, 18, 2, 0)),
		new WidgetLine("New icons for the first screen", "APP-209 · In Review", null, "#6FBF73", new DateTime(2026, 12, 27, 11, 0, 0)),
		new WidgetLine("Sign in again after an update", "APP-201 · Todo", null, "#C9C1B8", new DateTime(2026, 12, 26, 10, 0, 0)),
		new WidgetLine("Texts for the help page", "WEB-77 · Todo", null, "#C9C1B8", new DateTime(2026, 12, 24, 10, 0, 0))
	}, 4);

	protected override void Connect() => AskKey("Linear", Kind, "Settings, Security & access, Personal API keys");

	internal override void Menu(ContextMenu m) => KeyMenu(m, "Linear", Kind, "https://linear.app/settings/account/security");
}

// ===== what apps have told Windows

internal static class WidgetNotes
{
	internal sealed record Note(string App, string Title, string Text, string From, DateTime When);

	private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Notifications");

	private static Note[]? _known;

	private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private static DateTime _stamp;

	private static bool _busy;

	// The notifications Windows keeps (those in its notification center), newest first. They are only read, on this PC, and
	// only when Windows has written new ones.
	internal static Note[]? Now()
	{
		if (!SettingsStore.ReadOnlyDiagnostics && !_busy)
		{
			_busy = true;
			Look();
		}
		return _known;
	}

	private static async void Look()
	{
		try
		{
			Note[]? found = await Task.Run(delegate
			{
				string path = Path.Combine(Folder, "wpndatabase.db");
				DateTime stamp = new[] { path, path + "-wal" }.Max(File.GetLastWriteTimeUtc);
				if (stamp == _stamp)
				{
					return null;
				}
				Note[] list = Load(path);
				_stamp = stamp;
				lock (Names)
				{
					foreach (string app in list.Select(n => n.App).Distinct().Where(a => !Names.ContainsKey(a)))
					{
						Names[app] = NameFromShell(app) ?? Plain(app);
					}
				}
				return list;
			});
			if (found != null)
			{
				_known = found;
				_busy = false;
				Widgets.Refresh("news");
				Widgets.Refresh("slack");
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: notifications: " + ex.GetType().Name + " " + ex.HResult.ToString("X8"));
			_known ??= Array.Empty<Note>();
		}
		finally
		{
			_busy = false;
		}
	}

	internal static string NameOf(string app)
	{
		lock (Names)
		{
			return Names.TryGetValue(app, out string? name) ? name : Plain(app);
		}
	}

	// "com.squirrel.slack.slack" and "Vendor.App_abc123!App" in words.
	internal static string Plain(string app)
	{
		string s = app.Split('!')[0].Split('_')[0];
		string last = s.Split('.', '\\').LastOrDefault(p => p.Length > 1) ?? s;
		return last.Length == 0 ? app : char.ToUpperInvariant(last[0]) + last.Substring(1);
	}

	private static string? NameFromShell(string app)
	{
		if (SHParseDisplayName("shell:AppsFolder\\" + app, 0, out nint item, 0u, out _) != 0)
		{
			return null;
		}
		nint text = 0;
		try
		{
			return SHGetNameFromIDList(item, 0, out text) == 0 ? Marshal.PtrToStringUni(text) : null;
		}
		finally
		{
			Marshal.FreeCoTaskMem(text);
			Marshal.FreeCoTaskMem(item);
		}
	}

	private static Note[] Load(string path)
	{
		List<Note> list = new List<Note>();
		nint db = 0, ask = 0;
		try
		{
			if (sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out db, 0x8001, 0) != 0)   // read only, one thread
			{
				throw new IOException();
			}
			sqlite3_busy_timeout(db, 400);
			const string sql = "select h.PrimaryId, n.Payload, n.ArrivalTime from Notification n join NotificationHandler h on h.RecordId = n.HandlerId where n.Type = 'toast' order by n.ArrivalTime desc limit 120\0";
			if (sqlite3_prepare_v2(db, Encoding.UTF8.GetBytes(sql), -1, out ask, 0) != 0)
			{
				throw new InvalidDataException();
			}
			while (sqlite3_step(ask) == 100)
			{
				string app = Marshal.PtrToStringUTF8(sqlite3_column_text(ask, 0)) ?? "";
				nint body = sqlite3_column_blob(ask, 1);
				int length = sqlite3_column_bytes(ask, 1);
				if (app.Length == 0 || body == 0 || length <= 0 || length > 1 << 20)
				{
					continue;
				}
				byte[] xml = new byte[length];
				Marshal.Copy(body, xml, 0, length);
				if (Read(app, Encoding.UTF8.GetString(xml), DateTime.FromFileTimeUtc(Math.Max(0L, sqlite3_column_int64(ask, 2))).ToLocalTime()) is Note n)
				{
					list.Add(n);
				}
			}
		}
		finally
		{
			sqlite3_finalize(ask);
			sqlite3_close(db);
		}
		return list.ToArray();
	}

	// The texts of one notification: a title, the rest, and the site a browser names under it.
	internal static Note? Read(string app, string xml, DateTime when)
	{
		try
		{
			XElement? binding = XDocument.Parse(xml.TrimEnd('\0').TrimStart((char)0xFEFF)).Root?.Element("visual")?.Elements("binding").FirstOrDefault();
			if (binding == null)
			{
				return null;
			}
			string Clean(XElement t) => string.Join(" ", t.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
			XElement[] texts = binding.Descendants("text").ToArray();
			string from = texts.Where(t => (string?)t.Attribute("placement") == "attribution").Select(Clean).FirstOrDefault() ?? "";
			string[] lines = texts.Where(t => t.Attribute("placement") == null).Select(Clean).Where(t => t.Length > 0).ToArray();
			return lines.Length == 0 ? null : new Note(app, lines[0], string.Join(" ", lines.Skip(1)), from, when);
		}
		catch (System.Xml.XmlException)
		{
			return null;
		}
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
	[DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string name, nint context, out nint item, uint ask, out uint got);
	[DllImport("shell32.dll")] private static extern int SHGetNameFromIDList(nint item, int form, out nint name);
}

// The latest notifications: of every app or the chosen ones, or of one service (Slack) from its app or the browser.
internal sealed class NewsView : ListCard
{
	private readonly string? _service;

	internal NewsView(string? service = null)
	{
		_service = service;
	}

	protected override string Title => _service == null ? "Notifications" : "Slack";

	protected override int Sign => _service == null ? 0xEA8F : 0xE8BD;

	protected override string? Home => _service == null ? null : WidgetNotes.Now()?.FirstOrDefault(n => Matches(n) && n.App.Contains(_service, StringComparison.OrdinalIgnoreCase)) is { } n ? "app:" + n.App
		: AppLauncher.PackagedApp(Title) is string app ? "app:" + app : "https://app.slack.com/client";

	internal override bool OnlyWhenSeen => true;

	private string[] Only => (Item.Get("only") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);

	private bool Matches(WidgetNotes.Note n) => _service != null
		? n.App.Contains(_service, StringComparison.OrdinalIgnoreCase) || n.From.Contains(_service + ".com", StringComparison.OrdinalIgnoreCase)
		: Only is { Length: 0 } || Only.Contains(n.App, StringComparer.OrdinalIgnoreCase);

	protected override WidgetLines? Read()
	{
		WidgetNotes.Note[]? all = WidgetNotes.Now();
		if (all == null)
		{
			return null;
		}
		WidgetNotes.Note[] mine = all.Where(Matches).ToArray();
		if (_service == null)
		{
			return mine.Length == 0 ? WidgetLines.Say("No notifications.") : new WidgetLines(mine.Take(8).Select(Line).ToArray(), mine.Length);
		}
		WidgetNotes.Note[] earlier = Keep(mine);
		return mine.Length + earlier.Length == 0 ? WidgetPulse.Now()?.Say(DateTime.Now) ?? WidgetLines.Say("New messages from Slack show here.")
			: new WidgetLines(mine.Select(Line).Concat(earlier.Select(n => Line(n) with { Color = "#8C857D" })).Take(8).ToArray(), mine.Length);
	}

	// A message that has been read leaves Windows' list. The latest ones stay on the card, with a grey dot, as long as the
	// launcher runs; they are never written down.
	private static readonly List<WidgetNotes.Note> Kept = new List<WidgetNotes.Note>();

	internal static WidgetNotes.Note[] Keep(WidgetNotes.Note[] mine)
	{
		WidgetNotes.Note[] gone = Kept.Except(mine).ToArray();
		Kept.Clear();
		Kept.AddRange(mine.Concat(gone).OrderByDescending(n => n.When).Take(8));
		return Kept.Except(mine).ToArray();
	}

	private WidgetLine Line(WidgetNotes.Note n) => new WidgetLine(n.Title, _service != null ? n.Text : WidgetNotes.NameOf(n.App) + (n.Text.Length > 0 ? " · " + n.Text : ""), "app:" + n.App, null, n.When);

	protected override WidgetLines Pretend() => _service != null && WidgetPulse.Qa != null ? WidgetPulse.Qa.Say(new DateTime(2026, 12, 27, 18, 30, 0)) : new WidgetLines(_service != null ? new[]
	{
		new WidgetLine("Maria in #design", "The new icons are up, have a look when you can", null, null, new DateTime(2026, 12, 27, 18, 21, 0)),
		new WidgetLine("Nikos", "Lunch tomorrow?", null, null, new DateTime(2026, 12, 27, 17, 40, 0)),
		new WidgetLine("Release in #general", "Version 4.2 is out", null, null, new DateTime(2026, 12, 27, 15, 5, 0))
	} : new[]
	{
		new WidgetLine("Maria in #design", "Slack · The new icons are up", null, null, new DateTime(2026, 12, 27, 18, 21, 0)),
		new WidgetLine("Dentist", "Calendar · Tomorrow at 10:00", null, null, new DateTime(2026, 12, 27, 17, 30, 0)),
		new WidgetLine("Download finished", "Browser · holiday-photos.zip", null, null, new DateTime(2026, 12, 27, 16, 2, 0)),
		new WidgetLine("Backup is done", "Files · 214 new files", null, null, new DateTime(2026, 12, 27, 13, 0, 0))
	}, _service != null ? 3 : 4);

	internal override long Next(long now) => now + 5000;

	internal override void Menu(ContextMenu m)
	{
		if (_service != null)
		{
			if (Kept.Count > 0)
			{
				m.Items.Add(TaskbarContextMenu.Leaf("Clear read messages", 0xE74D, delegate
				{
					Kept.Clear();
					Refresh();
				}));
			}
			return;
		}
		string[] only = Only;
		m.Items.Add(TaskbarContextMenu.Choice("Every app", only.Length == 0, delegate { Choose(Array.Empty<string>()); }));
		foreach (string app in (WidgetNotes.Now() ?? Array.Empty<WidgetNotes.Note>()).Select(n => n.App).Concat(only).Distinct(StringComparer.OrdinalIgnoreCase).Take(12))
		{
			bool on = only.Contains(app, StringComparer.OrdinalIgnoreCase);
			m.Items.Add(TaskbarContextMenu.Choice(WidgetNotes.NameOf(app), on, delegate { Choose(on ? only.Where(a => !string.Equals(a, app, StringComparison.OrdinalIgnoreCase)).ToArray() : only.Append(app).ToArray()); }));
		}
	}

	private void Choose(string[] apps)
	{
		if (apps.Length == 0)
		{
			Item.Set.Remove("only");
		}
		else
		{
			Item.Set["only"] = string.Join("|", apps);
		}
		Changed?.Invoke();
		Refresh();
	}
}

// ===== map

internal sealed class MapView : WidgetView
{
	private Grid? _host;

	private Image? _picture;

	private TextBlock? _name;

	private string _shown = "";

	private int _turn;

	private static readonly string Cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "cache", "map");

	private static readonly Dictionary<string, (double Lat, double Lon, string Name)?> Cities = new Dictionary<string, (double, double, string)?>(StringComparer.OrdinalIgnoreCase);

	private int Zoom => int.TryParse(Item.Get("zoom"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int z) ? Math.Clamp(z, 2, 18) : 12;

	// The chosen place, or the launcher's city.
	private (double Lat, double Lon, string Name)? Place()
	{
		if (double.TryParse(Item.Get("lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) && double.TryParse(Item.Get("lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lon) && Math.Abs(lat) <= 85.0 && Math.Abs(lon) <= 180.0)
		{
			return (lat, lon, Item.Get("place") ?? "");
		}
		string city = SettingsStore.FastSnapshot.WeatherCity;
		if (!Cities.TryGetValue(city, out (double, double, string)? known) && !SettingsStore.ReadOnlyDiagnostics)
		{
			Cities[city] = null;
			FindCity(city);
		}
		return known;
	}

	private static async void FindCity(string city)
	{
		try
		{
			PlaceCandidate? found = (await PlaceSearchService.Shared.SearchAsync(city)).Data?.FirstOrDefault();
			if (found != null)
			{
				Cities[city] = (found.Latitude, found.Longitude, found.Name);
				Widgets.Refresh("map");
				return;
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: map: " + ex.GetType().Name);
		}
		Cities.Remove(city);
	}

	internal override FrameworkElement Build()
	{
		_shown = "";
		_host = new Grid { Background = Tone.Lift };
		_picture = new Image { Stretch = Stretch.UniformToFill };
		_host.Children.Add(Sample ? new WidgetRoads { IsDark = Tone.IsDark } : _picture);
		System.Windows.Shapes.Ellipse pin = new System.Windows.Shapes.Ellipse { Width = 16.0, Height = 16.0, Fill = Tone.Accent, Stroke = Brushes.White, StrokeThickness = 2.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		_host.Children.Add(pin);
		_name = Text("", 13.0, weight: FontWeights.SemiBold);
		StackPanel two = new StackPanel { Margin = new Thickness(16.0, 26.0, 16.0, 11.0) };
		two.Children.Add(_name);
		two.Children.Add(Text("© OpenStreetMap", 9.5, Tone.Ink2));
		Color shade = Tone.IsDark ? Color.FromRgb(0x17, 0x13, 0x10) : Color.FromRgb(0xF7, 0xF3, 0xEE);
		LinearGradientBrush fade = new LinearGradientBrush(Color.FromArgb(0x00, shade.R, shade.G, shade.B), Color.FromArgb(0xE6, shade.R, shade.G, shade.B), 90.0);
		fade.GradientStops.Add(new GradientStop(Color.FromArgb(0xB4, shade.R, shade.G, shade.B), 0.45));
		fade.Freeze();
		_host.Children.Add(new Border { Background = fade, VerticalAlignment = VerticalAlignment.Bottom, Child = two });
		_host.MouseWheel += delegate(object _, MouseWheelEventArgs e)
		{
			e.Handled = true;
			Step(e.Delta > 0 ? 1 : -1);
		};
		_host.MouseLeftButtonUp += delegate
		{
			if (!Sample && Place() is { } p)
			{
				string at = Number(p.Lat) + "," + Number(p.Lon);
				WidgetFeeds.Open(Item.Get("with") == "osm" ? $"https://www.openstreetmap.org/?mlat={Number(p.Lat)}&mlon={Number(p.Lon)}#map={Zoom}/{Number(p.Lat)}/{Number(p.Lon)}" : "https://www.google.com/maps/search/?api=1&query=" + Uri.EscapeDataString(at));
			}
		};
		return _host;
	}

	private static string Number(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

	private void Step(int by)
	{
		int z = Math.Clamp(Zoom + by, 2, 18);
		if (!Sample && z != Zoom)
		{
			Item.Set["zoom"] = z.ToString(CultureInfo.InvariantCulture);
			Changed?.Invoke();
			Refresh();
		}
	}

	internal override void Refresh()
	{
		if (_name == null)
		{
			return;
		}
		if (Sample)
		{
			_name.Text = "Athens";
			return;
		}
		if (Place() is not { } p)
		{
			_name.Text = "Looking for the place";
			return;
		}
		_name.Text = p.Name;
		int zoom = Zoom;
		string key = Number(p.Lat) + " " + Number(p.Lon) + " " + zoom;
		if (key != _shown && !SettingsStore.ReadOnlyDiagnostics)
		{
			_shown = key;
			Draw(p.Lat, p.Lon, zoom, ++_turn);
		}
	}

	private async void Draw(double lat, double lon, int zoom, int turn)
	{
		(double w, double h) = Widgets.SizeOf(Size);
		bool dark = Tone.IsDark;
		try
		{
			await Task.Delay(180);   // the wheel goes on turning
			if (turn != _turn)
			{
				return;
			}
			BitmapSource? made = await Task.Run(() => Compose(lat, lon, zoom, (int)w, (int)h, dark));
			if (turn != _turn || _picture == null)
			{
				return;
			}
			if (made != null)
			{
				_picture.Source = made;
				return;
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: map: " + ex.GetType().Name);
		}
		if (turn == _turn)
		{
			_shown = "";   // no answer: again at the next refresh
		}
	}

	// Where a place lies in the whole map of a zoom step, in pixels (256 to a tile).
	internal static (double X, double Y) Pixel(double lat, double lon, int zoom)
	{
		double all = 256.0 * (1 << zoom), s = Math.Sin(lat * Math.PI / 180.0);
		return ((lon + 180.0) / 360.0 * all, (0.5 - Math.Log((1.0 + s) / (1.0 - s)) / (4.0 * Math.PI)) * all);
	}

	private static async Task<BitmapSource?> Compose(double lat, double lon, int zoom, int w, int h, bool dark)
	{
		(double cx, double cy) = Pixel(lat, lon, zoom);
		int left = (int)Math.Round(cx - w / 2.0), top = (int)Math.Round(cy - h / 2.0), side = 1 << zoom;
		byte[] all = new byte[w * h * 4];
		Array.Fill(all, (byte)(dark ? 0xD8 : 0xE8));
		bool any = false;
		for (int ty = (int)Math.Floor(top / 256.0); ty * 256 < top + h; ty++)
		{
			for (int tx = (int)Math.Floor(left / 256.0); tx * 256 < left + w; tx++)
			{
				if (ty < 0 || ty >= side || await Tile(zoom, ((tx % side) + side) % side, ty).ConfigureAwait(false) is not byte[] tile)
				{
					continue;
				}
				any = true;
				for (int y = Math.Max(0, ty * 256 - top); y < Math.Min(h, (ty + 1) * 256 - top); y++)
				{
					int from = Math.Max(0, tx * 256 - left), to = Math.Min(w, (tx + 1) * 256 - left);
					Buffer.BlockCopy(tile, ((y + top - ty * 256) * 256 + from + left - tx * 256) * 4, all, (y * w + from) * 4, (to - from) * 4);
				}
			}
		}
		if (!any)
		{
			return null;
		}
		if (dark)
		{
			Darken(all);
		}
		BitmapSource b = BitmapSource.Create(w, h, 96.0, 96.0, PixelFormats.Bgr32, null, all, w * 4);
		b.Freeze();
		return b;
	}

	// The same map at night: light and dark change places, the hues stay but quieter (blue water, green parks), a little warm.
	internal static void Darken(byte[] bgr)
	{
		for (int i = 0; i + 3 < bgr.Length; i += 4)
		{
			double b = 255 - bgr[i], g = 255 - bgr[i + 1], r = 255 - bgr[i + 2];
			double nr = -0.574 * r + 1.430 * g + 0.144 * b, ng = 0.426 * r + 0.430 * g + 0.144 * b, nb = 0.426 * r + 1.430 * g - 0.856 * b;
			double grey = 0.45 * (0.213 * nr + 0.715 * ng + 0.072 * nb);
			bgr[i] = (byte)Math.Clamp((nb * 0.55 + grey) * 0.74 + 22.0, 0.0, 255.0);
			bgr[i + 1] = (byte)Math.Clamp((ng * 0.55 + grey) * 0.78 + 25.0, 0.0, 255.0);
			bgr[i + 2] = (byte)Math.Clamp((nr * 0.55 + grey) * 0.82 + 29.0, 0.0, 255.0);
		}
	}

	// A tile is kept for a month: the map is asked for once, as OpenStreetMap wishes.
	private static async Task<byte[]?> Tile(int z, int x, int y)
	{
		string path = Path.Combine(Cache, $"{z}-{x}-{y}.png");
		byte[]? png = null;
		try
		{
			if (File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < TimeSpan.FromDays(30))
			{
				png = File.ReadAllBytes(path);
			}
			else
			{
				png = await WidgetFeeds.Bytes($"https://tile.openstreetmap.org/{z}/{x}/{y}.png").ConfigureAwait(false);
				Directory.CreateDirectory(Cache);
				File.WriteAllBytes(path, png);
				Trim();
			}
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
		{
			if (png == null && File.Exists(path))
			{
				png = File.ReadAllBytes(path);   // an old one is better than none
			}
		}
		if (png == null)
		{
			return null;
		}
		try
		{
			BitmapSource s = new FormatConvertedBitmap(BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad), PixelFormats.Bgr32, null, 0.0);
			if (s.PixelWidth != 256 || s.PixelHeight != 256)
			{
				return null;
			}
			byte[] pixels = new byte[256 * 256 * 4];
			s.CopyPixels(pixels, 256 * 4, 0);
			return pixels;
		}
		catch (Exception ex) when (ex is NotSupportedException or FileFormatException)
		{
			File.Delete(path);
			return null;
		}
	}

	// At most some 10 MB of tiles: the oldest go.
	private static void Trim()
	{
		FileInfo[] all = new DirectoryInfo(Cache).GetFiles("*.png");
		foreach (FileInfo old in all.Length <= 600 ? Array.Empty<FileInfo>() : all.OrderBy(f => f.LastWriteTimeUtc).Take(all.Length - 500).ToArray())
		{
			old.Delete();
		}
	}

	internal override long Next(long now) => now + 300000;

	internal override void Dispose() => _turn++;

	internal override void Menu(ContextMenu m)
	{
		string name = Sample ? "" : Place()?.Name ?? "";
		m.Items.Add(TaskbarContextMenu.Leaf(name.Length > 0 ? "Place: " + name : "Place", 0xE707, Choose));
		m.Items.Add(TaskbarContextMenu.Leaf("Directions to it", 0xE816, delegate
		{
			if (Place() is { } p)
			{
				WidgetFeeds.Open("https://www.google.com/maps/dir/?api=1&destination=" + Uri.EscapeDataString(Number(p.Lat) + "," + Number(p.Lon)));
			}
		}));
		m.Items.Add(TaskbarContextMenu.Leaf("Closer", 0xE8A3, delegate { Step(1); }));
		m.Items.Add(TaskbarContextMenu.Leaf("Farther", 0xE71F, delegate { Step(-1); }));
		foreach ((string id, string says) in new[] { ("", "A click opens Google Maps"), ("osm", "A click opens OpenStreetMap") })
		{
			m.Items.Add(TaskbarContextMenu.Choice(says, (Item.Get("with") ?? "") == id, delegate
			{
				Item.Set["with"] = id;
				Changed?.Invoke();
			}));
		}
	}

	private async void Choose()
	{
		string? said = TextPrompt.Show("An address, a city or a place (empty: the launcher's own city)", Item.Get("place") ?? "", "Map");
		if (said == null)
		{
			return;
		}
		if (said.Trim().Length == 0)
		{
			foreach (string key in new[] { "lat", "lon", "place", "zoom" })
			{
				Item.Set.Remove(key);
			}
			Changed?.Invoke();
			Refresh();
			return;
		}
		if (_name != null)
		{
			_name.Text = "Looking for the place";
		}
		(double Lat, double Lon, string Name, int Zoom)? found = null;
		try
		{
			byte[] json = await WidgetFeeds.Bytes("https://nominatim.openstreetmap.org/search?format=jsonv2&limit=1&q=" + Uri.EscapeDataString(said.Trim()));
			found = Found(Encoding.UTF8.GetString(json), said.Trim());
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: map: " + ex.GetType().Name);
		}
		if (found is { } f)
		{
			Item.Set["lat"] = Number(f.Lat);
			Item.Set["lon"] = Number(f.Lon);
			Item.Set["place"] = f.Name;
			Item.Set["zoom"] = f.Zoom.ToString(CultureInfo.InvariantCulture);
			Changed?.Invoke();
			Refresh();
		}
		else if (_name != null)
		{
			_name.Text = "Not found: " + said.Trim();
		}
	}

	internal static (double Lat, double Lon, string Name, int Zoom)? Found(string json, string said)
	{
		using JsonDocument d = JsonDocument.Parse(json);
		JsonElement first = d.RootElement.ValueKind == JsonValueKind.Array ? d.RootElement.EnumerateArray().FirstOrDefault() : default;
		if (first.ValueKind != JsonValueKind.Object || !double.TryParse(first.GetProperty("lat").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double lat)
			|| !double.TryParse(first.GetProperty("lon").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
		{
			return null;
		}
		string? name = first.TryGetProperty("name", out JsonElement n) ? n.GetString() : null;
		int rank = first.TryGetProperty("place_rank", out JsonElement r) && r.ValueKind == JsonValueKind.Number ? r.GetInt32() : 30;
		return (lat, lon, string.IsNullOrWhiteSpace(name) ? said : name, rank <= 4 ? 5 : rank <= 10 ? 8 : rank <= 16 ? 12 : 15);
	}
}

// A town that is not there, for the gallery: nothing is asked from the network before a card is chosen.
internal sealed class WidgetRoads : FrameworkElement
{
	internal bool IsDark;

	protected override void OnRender(DrawingContext dc)
	{
		Brush C(byte r, byte g, byte b) => WidgetTone.B(Color.FromRgb(r, g, b));
		double w = ActualWidth, h = ActualHeight;
		dc.PushClip(new RectangleGeometry(new Rect(0.0, 0.0, w, h)));
		dc.DrawRectangle(IsDark ? C(0x2A, 0x25, 0x21) : C(0xEE, 0xE9, 0xE1), null, new Rect(0.0, 0.0, w, h));
		dc.DrawEllipse(IsDark ? C(0x22, 0x36, 0x42) : C(0xAF, 0xD0, 0xDE), null, new Point(w * 0.96, h * 0.98), 120.0, 92.0);
		dc.DrawRoundedRectangle(IsDark ? C(0x2B, 0x3A, 0x2A) : C(0xCB, 0xDF, 0xBF), null, new Rect(w * 0.08, h * 0.14, 64.0, 46.0), 8.0, 8.0);
		Pen small = new Pen(IsDark ? C(0x43, 0x3B, 0x34) : Brushes.White, 4.0), large = new Pen(IsDark ? C(0x6A, 0x55, 0x3C) : C(0xF5, 0xD3, 0x92), 8.0);
		for (double x = -h; x < w + h; x += 44.0)
		{
			dc.DrawLine(small, new Point(x, 0.0), new Point(x + h * 0.35, h));
		}
		for (double y = 24.0; y < h + 90.0; y += 40.0)
		{
			dc.DrawLine(small, new Point(0.0, y), new Point(w, y - w * 0.22));
		}
		dc.DrawLine(large, new Point(-10.0, h * 0.72), new Point(w + 10.0, h * 0.30));
		dc.DrawLine(large, new Point(w * 0.30, -10.0), new Point(w * 0.62, h + 10.0));
		dc.Pop();
	}
}
