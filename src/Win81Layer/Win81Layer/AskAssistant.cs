#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// "Ask Claude": what goes along stands above, one line for the question below it. Enter opens the chat, Esc closes. So nobody sends
// anything they have not seen.
internal sealed class AskAssistant : SmallApp
{
	private const int NamesMost = 4;

	private readonly AskView.Service _who;

	private readonly string _words;

	private readonly string[] _files;

	private readonly bool _inApp;

	private readonly int _most;

	private TextBox _box = null!;

	private TextBlock _says = null!;

	private AskWindow.Key_ _main = null!;

	private string _typed = "";

	private bool _busy;

	internal AskAssistant(AskView.Service who, string words, string[] files, StyleKind? kind = null, bool? glass = null)
		: base("askwho", "Ask " + who.Name, "", 460.0, 240.0, 460.0, 120.0, canEnlarge: false, kind, glass)
	{
		(_who, _words, _files) = (who, words, files);
		_inApp = AskSend.InApp(who);
		_most = AskDesk.Here.Most(_inApp);
		ShowInTaskbar = false;
		Icon = AskSign.Picture(who.Id, 32, new SolidColorBrush(Color.FromRgb(0x9A, 0x8C, 0x80)));
		Dress();
		FrameworkElement page = (FrameworkElement)Host.Children[0];
		page.Measure(new Size(Width, double.PositiveInfinity));
		MinHeight = Height = Caption + Math.Ceiling(page.DesiredSize.Height);
		Loaded += delegate { BackToWork(); };
	}

	private double Caption => Kind switch { StyleKind.Mac => 52.0, StyleKind.Windows11 => 48.0, _ => 30.0 };

	protected override bool CanShrink => false;

	private AskPlan Plan => AskPlan.Make(_who, _inApp, _typed, _words, _files, _most);

	protected override void Fill()
	{
		double edge = Mac ? 20.0 : 18.0;
		StackPanel page = new StackPanel { Margin = new Thickness(edge, Mac ? 2.0 : Kind == StyleKind.Windows11 ? 4.0 : 16.0, edge, edge), VerticalAlignment = VerticalAlignment.Top };
		page.Children.Add(Pane(Along(), default));

		(Grid field, TextBox box) = Field("Your question, or nothing", double.NaN, lens: false);
		field.Height += Mac ? 6.0 : 4.0;
		((Border)field.Children[0]).CornerRadius = new CornerRadius(Kind switch { StyleKind.Mac => field.Height / 2.0, StyleKind.Windows11 => 5.0, StyleKind.Windows7 => 2.0, _ => 0.0 });
		field.Margin = new Thickness(0.0, 12.0, 0.0, 0.0);
		AskSign sign = new AskSign(_who.Id, 15.0, AskSign.Tone(L)) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(Mac ? 13.0 : 10.0, 0.0, 0.0, 0.0) };
		field.Children.Add(sign);
		double at = Mac ? 36.0 : 32.0;
		box.Margin = new Thickness(at, 0.0, 12.0, 1.0);
		((FrameworkElement)field.Children[2]).Margin = new Thickness(at + 2.0, 0.0, 12.0, 1.0);
		(_box, box.Text, box.MaxLength) = (box, _typed, 4000);
		box.TextChanged += delegate
		{
			_typed = box.Text;
			Told();
		};
		page.Children.Add(field);

		_says = Text("", 12.0, L.Ink2);
		(_says.TextWrapping, _says.TextTrimming, _says.LineHeight, _says.MinHeight) = (TextWrapping.Wrap, TextTrimming.None, 17.0, 34.0);
		_says.VerticalAlignment = VerticalAlignment.Top;
		_says.Margin = new Thickness(Mac ? 13.0 : 1.0, 9.0, 0.0, 0.0);
		page.Children.Add(_says);
		Told();

		StackPanel keys = Row();
		(keys.HorizontalAlignment, keys.Margin) = (HorizontalAlignment.Right, new Thickness(0.0, 10.0, 0.0, 0.0));
		_main = new AskWindow.Key_(L, "Ask", main: true, Go) { ToolTip = "Opens the chat (Enter)" };
		AskWindow.Key_ no = new AskWindow.Key_(L, "Cancel", main: false, Close) { ToolTip = "Nothing happens (Esc)" };
		foreach (AskWindow.Key_ k in Mac ? new[] { no, _main } : new[] { _main, no })
		{
			k.Margin = new Thickness(keys.Children.Count == 0 ? 0.0 : 8.0, 0.0, 0.0, 0.0);
			keys.Children.Add(k);
		}
		page.Children.Add(keys);
		Host.Children.Add(page);
	}

	private void Told()
	{
		string says = Plan.Says;
		if (_says.Text != says)
		{
			_says.Text = says;
		}
	}

	// What goes along: the beginning of the words, or the names of the files.
	private FrameworkElement Along()
	{
		StackPanel p = new StackPanel { Margin = new Thickness(Mac ? 14.0 : 12.0, 10.0, Mac ? 14.0 : 12.0, 11.0) };
		if (_files.Length > 0)
		{
			// (one that is left over is named too, and not called "1 more")
			int shown = _files.Length == NamesMost + 1 ? _files.Length : Math.Min(NamesMost, _files.Length);
			foreach (string f in _files.Take(shown))
			{
				TextBlock sign = new TextBlock { Text = ((char)Sign(f)).ToString(), FontFamily = PcSettingsWindow.Glyphs, FontSize = 14.0, Width = 24.0, Foreground = L.Ink2, VerticalAlignment = VerticalAlignment.Center };
				TextBlock name = Text(Path.GetFileName(f), 13.0, L.Ink);
				DockPanel line = new DockPanel { Height = 24.0, ToolTip = f };
				line.Children.Add(sign);
				line.Children.Add(name);
				p.Children.Add(line);
			}
			if (shown < _files.Length)
			{
				TextBlock more = Text("and " + (_files.Length - shown) + " more", 12.5, L.Ink2);
				more.Margin = new Thickness(24.0, 2.0, 0.0, 2.0);
				more.ToolTip = string.Join("\n", _files.Skip(shown).Take(30).Select(Path.GetFileName)) + (_files.Length - shown > 30 ? "\n..." : "");
				p.Children.Add(more);
			}
			if (_who.Id == "claude" && _files.Length > 20)
			{
				TextBlock many = Text("Claude takes at most 20 files in one chat.", 12.5, L.Ink2);
				many.Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
				p.Children.Add(many);
			}
			return p;
		}
		TextBlock words = Text(Beginning(_words), 13.0, L.Ink);
		(words.TextWrapping, words.TextTrimming, words.LineHeight, words.LineStackingStrategy, words.MaxHeight) = (TextWrapping.Wrap, TextTrimming.WordEllipsis, 19.0, LineStackingStrategy.BlockLineHeight, 57.0);
		AutomationProperties.SetName(words, "What goes along");
		p.Children.Add(words);
		TextBlock long_ = Text(_words.Length.ToString("N0", System.Globalization.CultureInfo.CurrentCulture) + (_words.Length == 1 ? " character" : " characters"), 12.0, L.Ink2);
		long_.Margin = new Thickness(0.0, 5.0, 0.0, 0.0);
		p.Children.Add(long_);
		return p;
	}

	private static int Sign(string file) => FileVerbs.IsPicture(file) ? 0xEB9F : FileVerbs.IsText(file) ? 0xE943 : 0xE8A5;

	// As much as three lines can show, on one line: no more than that is laid out, however long the whole is.
	internal static string Beginning(string words)
	{
		ReadOnlySpan<char> s = words.AsSpan().Trim();
		System.Text.StringBuilder b = new System.Text.StringBuilder(420);
		bool gap = false;
		for (int i = 0; i < s.Length && b.Length < 400; i++)
		{
			char c = s[i];
			if (char.IsWhiteSpace(c) || char.IsControl(c))
			{
				gap = b.Length > 0;
				continue;
			}
			if (gap)
			{
				b.Append(' ');
				gap = false;
			}
			b.Append(c);
		}
		if (b.Length >= 400)
		{
			if (char.IsHighSurrogate(b[^1]))
			{
				b.Length--;
			}
			b.Append('\u2026');
		}
		return b.ToString();
	}

	protected override void BackToWork()
	{
		_box.Focus();
		_box.CaretIndex = _box.Text.Length;
	}

	protected override bool Pressed(Key key, bool ctrl, bool shift, bool alt)
	{
		switch (key)
		{
		case Key.Enter when !alt:
			if (Keyboard.FocusedElement is AskWindow.Key_ k)
			{
				k.Press();
			}
			else
			{
				Go();
			}
			return true;
		case Key.Escape:
			Close();
			return true;
		}
		return false;
	}

	private void Go()
	{
		if (_busy)
		{
			return;
		}
		_busy = true;
		AskSend.Go(Plan, wrong =>
		{
			_busy = false;
			if (wrong == null)
			{
				Close();
			}
			else if (!IsOver)
			{
				Say(wrong, 6.0);
			}
		}, () => AskPlan.Make(_who, false, _typed, _words, _files, AskDesk.Here.Most(false)), () => !IsOver);
	}

	internal void QaType(string text) => _box.Text = text;

	internal void QaGo() => Go();

	internal bool QaKey(Key key) => Pressed(key, false, false, false);

	internal string QaSays => _says.Text;

	internal AskPlan QaPlan => Plan;
}
