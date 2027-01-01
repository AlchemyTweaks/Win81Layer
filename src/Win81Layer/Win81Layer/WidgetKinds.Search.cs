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

	// The sign before the field.
	protected virtual int SignOf => 0xE721;

	private static readonly Brush PaperInk = WidgetTone.B(WidgetTone.Hex(0x1A1A1A)), PaperInk2 = WidgetTone.B(WidgetTone.Hex(0x5E5E5E));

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

	internal override bool Titled => Size != "S";

	internal override FrameworkElement Build() => Size == "S" ? Bar() : Wide(new[] { ("images", "Images", 0xE8B9), ("youtube", "YouTube", 0xE714), ("maps", "Maps", 0xE707) });

	// The medium card: the line to write on, and three places under it.
	protected FrameworkElement Wide(IEnumerable<(string Id, string Says, int Glyph)> places)
	{
		double line = Math.Min(44.0, Room.Height * 0.42);
		UniformGrid three = new UniformGrid { Rows = 1, Margin = new Thickness(-4.0, 12.0, -4.0, 0.0) };
		foreach ((string id, string says, int glyph) in places)
		{
			three.Children.Add(Put(Chip(glyph, says, says, delegate { Go(id); }), 4.0, 0.0, 4.0));
		}
		return new DockPanel { Children = { To(Field(line, Says, Other(line - 12.0, 18.0), false), Dock.Top), three } };
	}

	// The small card is the field itself: a line to write on, and the browser it opens in.
	protected FrameworkElement Bar() => Field(52.0, Says, Other(36.0, 22.0), true);

	// The browser it opens in; a click chooses another one.
	private FrameworkElement Other(double side, double icon)
	{
		Browsers.Browser? b = Chosen;
		FrameworkElement sign = Icon(b, icon), browser = Press(sign, b == null ? "Choose the browser" : "Opens in " + b.Name + ". Click for another browser", ChooseBrowser, Tone.Mac ? side / 2.0 : null);
		browser.Width = browser.Height = side;
		browser.Cursor = Cursors.Arrow;
		return browser;
	}

	internal override double? CrossAt => Size == "S" ? 48.0 : null;

	// (the arrow stands where the cross would be while something is written)
	internal override bool Closable => Size != "S" || string.IsNullOrEmpty(_text?.Text);

	private FrameworkElement Icon(Browsers.Browser? b, double side)
	{
		if (b == null)
		{
			return Glyph(0xE774, side * 0.9, !Tone.Tiles || Tone.Contrast ? null : Size == "S" ? Tone.Ink2 : PaperInk2);
		}
		Image i = new Image { Width = side, Height = side, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
		AppsView.IconLater(new PinnedApp { Name = b.Name, LaunchPath = b.Exe, ExePath = b.Exe }, i, (int)Math.Ceiling(side * 1.5));
		return i;
	}

	// Whole: it is the whole card, which draws the body; otherwise a field in a card.
	protected FrameworkElement Field(double high, string says, FrameworkElement end, bool whole)
	{
		// (on a tile of 8.1 one writes on paper)
		bool paper = Tone.Tiles && !whole && !Tone.Contrast;
		Brush ink = paper ? PaperInk : Tone.Ink, soft = paper ? PaperInk2 : Tone.Ink2;
		double font = whole ? 15.0 : 14.0;
		Grid g = new Grid();
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Tone.Tiles && whole ? high : Math.Round(high * 0.86)) });
		g.ColumnDefinitions.Add(new ColumnDefinition());
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		end.Margin = new Thickness(0.0, 0.0, whole ? 8.0 : 5.0, 0.0);
		Grid.SetColumn(end, 3);
		g.Children.Add(end);
		if (Tone.Tiles && whole && !Tone.Contrast)
		{
			g.Children.Add(new System.Windows.Shapes.Rectangle { Fill = Tone.Sign });
			g.Children.Add(Glyph(SignOf, 18.0, Tone.OnSign));
		}
		else
		{
			g.Children.Add(Glyph(SignOf, whole ? 16.0 : 14.0, paper ? soft : whole ? Tone.Sign : Tone.Ink2));
		}
		TextBlock hint = Text(says, font, soft);
		hint.IsHitTestVisible = false;
		hint.VerticalAlignment = VerticalAlignment.Center;
		hint.Margin = new Thickness(Tone.Tiles && whole ? 12.0 : 2.0, 0.0, 8.0, 1.0);
		Grid.SetColumn(hint, 1);
		g.Children.Add(hint);
		double round = Tone.Contrast || Tone.Tiles ? 0.0 : whole ? WidgetCard.RadiusFor(Tone, high) : Tone.Mac ? high / 2.0 : Tone.Inner;
		Brush edge = whole ? Brushes.Transparent : paper ? Brushes.Transparent : Tone.Eleven || Tone.Seven || Tone.Contrast ? Tone.Line : Brushes.Transparent;
		// Windows 11 marks the line one writes on at its foot, the others all around
		System.Windows.Shapes.Rectangle foot = new System.Windows.Shapes.Rectangle { Height = 2.0, Fill = Tone.Accent, VerticalAlignment = VerticalAlignment.Bottom, Opacity = 0.0, IsHitTestVisible = false };
		Grid.SetColumnSpan(foot, 4);
		g.Children.Add(foot);
		if (Tone.Eleven)
		{
			g.Clip = new RectangleGeometry(new Rect(0.0, 0.0, (whole ? Widgets.SizeOf(Size, WidgetKind.Find("search")).W : Room.Width) - 2.0, high - 2.0), Math.Max(0.0, round - 1.0), Math.Max(0.0, round - 1.0));
		}
		Border pill = new Border { Height = high, CornerRadius = new CornerRadius(round), Background = whole ? Look.HitOnly : paper ? Brushes.White : Tone.Lift, BorderThickness = new Thickness(1.0), BorderBrush = edge, Child = g };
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
			Foreground = ink,
			CaretBrush = ink,
			SelectionBrush = paper ? PaperInk2 : Tone.Accent,
			FontFamily = Tone.Words,
			FontSize = font,
			IsHitTestVisible = false,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(Tone.Tiles && whole ? 10.0 : 0.0, 0.0, 6.0, 1.0),
			ContextMenu = null,
			MaxLength = 1500
		};
		AutomationProperties.SetName(text, says);
		Grid.SetColumn(text, 1);
		g.Children.Add(text);
		Button go = Round(0xE72A, Math.Min(32.0, high - 10.0), "Go", delegate { Go(); }, 12.0, plain: Tone.Tiles);
		((TextBlock)go.Content).Foreground = ink;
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
		text.GotKeyboardFocus += delegate
		{
			if (Tone.Eleven)
			{
				foot.Opacity = 1.0;
			}
			else
			{
				pill.BorderBrush = Tone.Accent;
			}
		};
		text.LostKeyboardFocus += delegate
		{
			pill.BorderBrush = edge;
			foot.Opacity = 0.0;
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
