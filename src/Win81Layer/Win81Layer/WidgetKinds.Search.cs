#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Win81Layer;

// The browsers installed on this PC, as Windows lists them, and the one it opens links with.
internal static class Browsers
{
	internal sealed record Browser(string Id, string Name, string Exe, string Args);

	private static Browser[]? _all;

	private static long _read;

	// Read again after ten minutes: a browser is installed or removed rarely.
	internal static Browser[] All()
	{
		if (_all == null || Environment.TickCount64 - _read > 600000)
		{
			_all = Read();
			_read = Environment.TickCount64;
		}
		return _all;
	}

	internal static Browser? Find(string? id) => id == null ? null : All().FirstOrDefault(b => string.Equals(b.Id, id, StringComparison.OrdinalIgnoreCase));

	internal static Browser? Default()
	{
		uint n = 1024;
		StringBuilder s = new StringBuilder((int)n);
		if (AssocQueryStringW(0u, 2 /* executable */, "https", "open", s, ref n) != 0 || s.Length == 0)
		{
			return null;
		}
		string exe = s.ToString();
		return All().FirstOrDefault(b => string.Equals(b.Exe, exe, StringComparison.OrdinalIgnoreCase));
	}

	private static Browser[] Read()
	{
		List<Browser> list = new List<Browser>();
		foreach ((RegistryHive hive, RegistryView view) in new[] { (RegistryHive.CurrentUser, RegistryView.Default), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32) })
		{
			try
			{
				using RegistryKey root = RegistryKey.OpenBaseKey(hive, view);
				using RegistryKey? clients = root.OpenSubKey("SOFTWARE\\Clients\\StartMenuInternet");
				foreach (string id in clients?.GetSubKeyNames() ?? Array.Empty<string>())
				{
					using RegistryKey? k = clients!.OpenSubKey(id), c = clients.OpenSubKey(id + "\\shell\\open\\command");
					(string exe, string args) = Split(c?.GetValue("") as string);
					// (Internet Explorer is still listed, but it only opens Edge)
					if (exe.Length > 0 && !exe.EndsWith("\\iexplore.exe", StringComparison.OrdinalIgnoreCase) && File.Exists(exe) && !list.Any(b => string.Equals(b.Id, id, StringComparison.OrdinalIgnoreCase) || (string.Equals(b.Exe, exe, StringComparison.OrdinalIgnoreCase) && b.Args == args)))
					{
						list.Add(new Browser(id, Short(k?.GetValue("") as string is { Length: > 0 } name && name[0] != '@' ? name : id), exe, args));
					}
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Browsers: " + ex.Message);
			}
		}
		return list.OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
	}

	// A command as it is registered: the program, and what is to be given to it.
	internal static (string Exe, string Args) Split(string? command)
	{
		string s = Environment.ExpandEnvironmentVariables(command ?? "").Trim();
		if (s.StartsWith('"'))
		{
			int end = s.IndexOf('"', 1);
			return end < 0 ? (s.Trim('"'), "") : (s.Substring(1, end - 1), s.Substring(end + 1).Trim());
		}
		int exe = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
		return exe < 0 ? (s, "") : (s.Substring(0, exe + 4), s.Substring(exe + 4).Trim());
	}

	internal static string Short(string name)
	{
		foreach (string maker in new[] { "Google ", "Microsoft ", "Mozilla " })
		{
			if (name.StartsWith(maker, StringComparison.OrdinalIgnoreCase) && name.Length > maker.Length)
			{
				return name.Substring(maker.Length);
			}
		}
		return name;
	}

	// Only web addresses are opened, in this browser or, without one, in the one Windows uses.
	internal static void Open(Browser? b, string link)
	{
		if (!Uri.TryCreate(link, UriKind.Absolute, out Uri? web) || web.Scheme is not ("https" or "http") || web.AbsoluteUri.Contains('"'))
		{
			return;
		}
		string address = web.AbsoluteUri;
		ShellLaunch.Run(delegate
		{
			if (b == null || !File.Exists(b.Exe))
			{
				WebOpen.Url(address);
			}
			else if (!AppLauncher.TryLaunch(b.Exe, (b.Args + " \"" + address + "\"").Trim(), null, false, out string? error))
			{
				Logger.Log("Widgets: " + b.Name + " did not open: " + error);
			}
		});
	}

	[DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
	private static extern int AssocQueryStringW(uint flags, int str, string assoc, string? extra, StringBuilder? output, ref uint length);
}

// ===== search: what is typed opens in the browser of the user's choice. Nothing is sent or kept while it is typed.

internal class SearchView : WidgetView
{
	internal static readonly (string Id, string Name, string Web, string Images)[] Engines =
	{
		("google", "Google", "https://www.google.com/search?q=", "https://www.google.com/search?udm=2&q="),
		("bing", "Bing", "https://www.bing.com/search?q=", "https://www.bing.com/images/search?q="),
		("duckduckgo", "DuckDuckGo", "https://duckduckgo.com/?q=", "https://duckduckgo.com/?iax=images&ia=images&q="),
		("brave", "Brave Search", "https://search.brave.com/search?q=", "https://search.brave.com/images?q=")
	};

	// Endings that look like an address but are files people look up.
	private static readonly string[] NotSites = { "js", "ts", "cs", "py", "go", "vb", "kt", "hs", "exe", "dll", "txt", "pdf", "doc", "docx", "xls", "xlsx", "png", "jpg", "jpeg", "gif", "zip", "rar", "iso", "ini", "json", "xml", "log", "bat", "cmd", "reg", "sys", "html", "css", "cpp", "java", "mp3", "mp4" };

	private static readonly Regex Site = new Regex("^(?:[\\p{L}\\d](?:[\\p{L}\\d-]*[\\p{L}\\d])?\\.)+(\\p{L}{2,24})(?::\\d{1,5})?(?:[/?#]\\S*)?$", RegexOptions.CultureInvariant);

	private TextBox? _text;

	internal static Action<Browsers.Browser?, string>? OpenForTest;

	protected Browsers.Browser? Chosen => Sample ? null : Browsers.Find(Item.Get("browser")) ?? Browsers.Default();

	private int Engine => Math.Max(0, Array.FindIndex(Engines, e => e.Id == Item.Get("engine")));

	// Where Enter leads: to an address if that is what was typed, otherwise to the results.
	internal static string? Target(string text, int engine)
	{
		text = text.Trim();
		if (text.Length == 0)
		{
			return null;
		}
		if (!text.Any(char.IsWhiteSpace))
		{
			if ((text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) && Uri.TryCreate(text, UriKind.Absolute, out Uri? typed) && typed.Host.Length > 0)
			{
				return typed.AbsoluteUri;
			}
			if (Regex.IsMatch(text, "^localhost(:\\d{1,5})?(/\\S*)?$", RegexOptions.IgnoreCase) && Uri.TryCreate("http://" + text, UriKind.Absolute, out Uri? own))
			{
				return own.AbsoluteUri;
			}
			if (Site.Match(text) is { Success: true } m && !NotSites.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase) && Uri.TryCreate("https://" + text, UriKind.Absolute, out Uri? site))
			{
				return site.AbsoluteUri;
			}
		}
		return Engines[engine].Web + Uri.EscapeDataString(text);
	}

	// The three small buttons: the same words elsewhere, or that place itself when nothing is typed.
	internal static string Place(string where, string text, int engine)
	{
		string q = Uri.EscapeDataString(text.Trim());
		return where switch
		{
			"youtube" => q.Length == 0 ? "https://www.youtube.com/" : "https://www.youtube.com/results?search_query=" + q,
			"maps" => q.Length == 0 ? "https://www.google.com/maps" : "https://www.google.com/maps/search/?api=1&query=" + q,
			_ => q.Length == 0 ? "https://" + new Uri(Engines[engine].Web).Host + "/" : Engines[engine].Images + q
		};
	}

	// What the empty field says.
	protected virtual string Says => "Search " + Engines[Engine].Name;

	protected string Typed => _text?.Text ?? "";

	protected virtual void Go(string? where = null)
	{
		string text = _text?.Text ?? "";
		string? link = where == null ? Target(text, Engine) : Place(where, text, Engine);
		if (link == null)
		{
			return;
		}
		Send(link);
	}

	protected void Send(string link)
	{
		if (OpenForTest != null)
		{
			OpenForTest(Chosen, link);
		}
		else if (!Sample && !SettingsStore.ReadOnlyDiagnostics)
		{
			Browsers.Open(Chosen, link);
		}
		Written();
	}

	// The field is empty again and the keys go back where they were.
	protected void Written()
	{
		if (_text != null)
		{
			_text.Text = "";
		}
		Owner?.EndWriting();
	}

	internal override FrameworkElement Build()
	{
		if (Size == "S")
		{
			return Bar();
		}
		DockPanel all = new DockPanel { Margin = new Thickness(16.0, 12.0, 16.0, 14.0), LastChildFill = false };
		FrameworkElement head = Head("Search");
		DockPanel.SetDock(head, Dock.Top);
		all.Children.Add(head);
		FrameworkElement line = Field(42.0, Says);
		line.Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
		DockPanel.SetDock(line, Dock.Top);
		all.Children.Add(line);
		FrameworkElement places = Places(new[] { ("images", "Images", 0xE8B9), ("youtube", "YouTube", 0xE714), ("maps", "Maps", 0xE707) });
		DockPanel.SetDock(places, Dock.Bottom);
		all.Children.Add(places);
		return all;
	}

	// The card's name and, at the end, the browser it opens in.
	protected FrameworkElement Head(string says)
	{
		Browsers.Browser? b = Chosen;
		DockPanel head = new DockPanel { LastChildFill = false, Height = 26.0 };
		TextBlock title = Text(says, 13.0, Tone.Accent, FontWeights.SemiBold);
		title.VerticalAlignment = VerticalAlignment.Center;
		head.Children.Add(title);
		StackPanel who = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8.0, 0.0, 8.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
		who.Children.Add(Icon(b, 16.0));
		TextBlock label = Text(b?.Name ?? "Browser", 12.0, Tone.Ink2);
		label.MaxWidth = 130.0;
		label.Margin = new Thickness(6.0, 0.0, 6.0, 1.0);
		label.VerticalAlignment = VerticalAlignment.Center;
		who.Children.Add(label);
		who.Children.Add(new TextBlock { Text = "\uE70D", FontFamily = Symbols, FontSize = 8.0, Foreground = Tone.Ink2, VerticalAlignment = VerticalAlignment.Center });
		Border browser = Press(who, "Choose the browser", ChooseBrowser, 13.0);
		browser.Margin = new Thickness(0.0, 0.0, 16.0, 0.0);   // (the cross that closes the card comes beside it)
		DockPanel.SetDock(browser, Dock.Right);
		head.Children.Add(browser);
		return head;
	}

	// The three small buttons at the foot.
	protected FrameworkElement Places(IEnumerable<(string Id, string Says, int Glyph)> buttons)
	{
		UniformGrid places = new UniformGrid { Rows = 1, Height = 32.0, Margin = new Thickness(-3.0, 0.0, -3.0, 0.0) };
		foreach ((string id, string says, int glyph) in buttons)
		{
			StackPanel s = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
			s.Children.Add(new TextBlock { Text = ((char)glyph).ToString(), FontFamily = Symbols, FontSize = 13.0, Foreground = Tone.Accent, VerticalAlignment = VerticalAlignment.Center });
			TextBlock t = Text(says, 12.5);
			t.Margin = new Thickness(7.0, 0.0, 0.0, 1.0);
			t.VerticalAlignment = VerticalAlignment.Center;
			s.Children.Add(t);
			Border one = Press(s, says, delegate { Go(id); }, 16.0);
			one.Margin = new Thickness(3.0, 0.0, 3.0, 0.0);
			places.Children.Add(one);
		}
		return places;
	}

	// The small card is the field itself: a line to write on, and the browser it opens in.
	protected FrameworkElement Bar()
	{
		Browsers.Browser? b = Chosen;
		FrameworkElement icon = Icon(b, 22.0);
		icon.HorizontalAlignment = HorizontalAlignment.Center;
		Border browser = Press(icon, b == null ? "Choose the browser" : "Opens in " + b.Name + ". Click for another browser", ChooseBrowser, 18.0);
		browser.Width = browser.Height = 36.0;
		browser.Cursor = Cursors.Arrow;
		return Field(52.0, Says, browser);
	}

	internal override double? CrossAt => Size == "S" ? 48.0 : null;

	// (the arrow stands where the cross would be while something is written)
	internal override bool Closable => Size != "S" || string.IsNullOrEmpty(_text?.Text);

	private Border Press(UIElement inside, string name, Action click, double round)
	{
		Border b = new Border { Background = Look.HitOnly, CornerRadius = new CornerRadius(Look.Premium ? round : 0.0), Child = inside, ToolTip = name };
		AutomationProperties.SetName(b, name);
		b.MouseEnter += delegate { b.Background = Tone.Lift; };
		b.MouseLeave += delegate { b.Background = Look.HitOnly; };
		b.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
		{
			e.Handled = true;
			click();
		};
		return b;
	}

	private FrameworkElement Icon(Browsers.Browser? b, double side)
	{
		if (b == null)
		{
			return new TextBlock { Text = "\uE774", FontFamily = Symbols, FontSize = side, Foreground = Tone.Accent, VerticalAlignment = VerticalAlignment.Center };
		}
		Image i = new Image { Width = side, Height = side, VerticalAlignment = VerticalAlignment.Center };
		RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
		AppsView.IconLater(new PinnedApp { Name = b.Name, LaunchPath = b.Exe, ExePath = b.Exe }, i, (int)Math.Ceiling(side * 1.5));
		return i;
	}

	// With something at its end it is the whole card, which draws the glass; otherwise a field in a card.
	protected FrameworkElement Field(double high, string says, FrameworkElement? end = null)
	{
		Grid g = new Grid();
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(high * 0.9) });
		g.ColumnDefinitions.Add(new ColumnDefinition());
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		double font = end == null ? 14.0 : 15.0;
		if (end != null)
		{
			end.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
			Grid.SetColumn(end, 3);
			g.Children.Add(end);
		}
		g.Children.Add(new TextBlock { Text = "\uE721", FontFamily = Symbols, FontSize = 14.0, Foreground = Tone.Ink2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
		TextBlock hint = Text(says, font, Tone.Ink2);
		hint.IsHitTestVisible = false;
		hint.VerticalAlignment = VerticalAlignment.Center;
		hint.Margin = new Thickness(2.0, 0.0, 8.0, 1.0);
		Grid.SetColumn(hint, 1);
		g.Children.Add(hint);
		Border pill = new Border { Height = high, CornerRadius = new CornerRadius(Look.Premium ? high / 2.0 : 0.0), Background = end == null ? Tone.Lift : Look.HitOnly, BorderThickness = new Thickness(1.0), BorderBrush = Brushes.Transparent, Child = g };
		if (Sample)
		{
			return pill;
		}
		FrameworkElementFactory inner = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
		TextBox text = _text = new TextBox
		{
			Template = new ControlTemplate(typeof(TextBox)) { VisualTree = inner },
			Background = Look.HitOnly,
			BorderThickness = default,
			Foreground = Tone.Ink,
			CaretBrush = Tone.Ink,
			SelectionBrush = Tone.Accent,
			FontSize = font,
			IsHitTestVisible = false,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(0.0, 0.0, 6.0, 1.0),
			ContextMenu = null,
			MaxLength = 1500
		};
		AutomationProperties.SetName(text, says);
		Grid.SetColumn(text, 1);
		g.Children.Add(text);
		Button go = Round(0xE72A, Math.Min(32.0, high - 10.0), "Go", delegate { Go(); }, 12.0);
		go.Margin = new Thickness(0.0, 0.0, 5.0, 0.0);
		go.Visibility = Visibility.Collapsed;
		Grid.SetColumn(go, 2);
		g.Children.Add(go);
		pill.Cursor = Cursors.IBeam;
		go.Cursor = Cursors.Arrow;
		// a click anywhere in the field writes there; until then the card can be dragged by it too
		pill.MouseLeftButtonUp += delegate
		{
			text.IsHitTestVisible = true;
			Owner?.StartWriting();
			text.Focus();
		};
		text.TextChanged += delegate
		{
			bool any = text.Text.Length > 0;
			hint.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
			go.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
			Owner?.CrossAgain();
		};
		text.GotKeyboardFocus += delegate { pill.BorderBrush = Tone.Accent; };
		text.LostKeyboardFocus += delegate
		{
			pill.BorderBrush = Brushes.Transparent;
			text.IsHitTestVisible = false;
		};
		text.KeyDown += delegate(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
			{
				e.Handled = true;
				Go();
			}
		};
		return pill;
	}

	// ----- choices

	protected void Choose(string key, string? value)
	{
		if (value == null)
		{
			Item.Set.Remove(key);
		}
		else
		{
			Item.Set[key] = value;
		}
		Changed?.Invoke();
		Owner?.Rebuild(Tone);
	}

	protected MenuItem[] BrowserRows()
	{
		Browsers.Browser? now = Browsers.Find(Item.Get("browser")), usual = Browsers.Default();
		return Browsers.All().Select(b => TaskbarContextMenu.Choice(b.Name, now?.Id == b.Id, delegate { Choose("browser", b.Id); }))
			.Prepend(TaskbarContextMenu.Choice(usual == null ? "The one Windows uses" : "The one Windows uses (" + usual.Name + ")", now == null, delegate { Choose("browser", null); })).ToArray();
	}

	private void ChooseBrowser()
	{
		if (Sample || Owner == null)
		{
			return;
		}
		ContextMenu m = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"], Placement = PlacementMode.MousePoint, PlacementTarget = Owner };
		TaskbarContextMenu.ApplyTheme(m);
		m.Items.Add(TaskbarContextMenu.Caption("Browser"));
		foreach (MenuItem i in BrowserRows())
		{
			m.Items.Add(i);
		}
		TaskbarWindow.OpenMenu(m);
	}

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Sub("Browser", 0xE774, BrowserRows().Cast<object>().ToArray()));
		m.Items.Add(TaskbarContextMenu.Sub("Search with", 0xE721, Engines.Select((e, i) => (object)TaskbarContextMenu.Choice(e.Name, i == Engine, delegate { Choose("engine", e.Id); })).ToArray()));
	}
}
