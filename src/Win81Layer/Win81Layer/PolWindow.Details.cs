#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// The right side: one policy with its state, its options, what it writes and what it is for; and the page of changes made here.
internal sealed partial class PolWindow
{
	private Row? _row;

	private PolChoice _is = new PolChoice(), _draft = new PolChoice();

	private PolChoice? _options;   // what was last chosen as options, kept while the state goes to and fro

	private StackPanel _writes = null!;

	private FilesButton? _apply, _revert;

	private TextBlock? _wrong;

	private Action? _firstOption;

	private bool Dirty => _row != null && !_draft.Same(_is);

	internal void Choose(Row? r)
	{
		if (r == null || r == _row)
		{
			return;
		}
		if (Dirty)
		{
			string left = _row!.P.Title;
			Row back = _row;
			Ask("\"" + left + "\" was changed but not applied.", ("Apply", delegate { Apply(() => Choose(r)); }), ("Leave it as it was", delegate { Revert(); Choose(r); }));
			_list.Select(back.Id, show: false, tell: false);
			return;
		}
		_row = r;
		ReadRow();
		Details();
	}

	// From a policy's own menu. (Another one that was changed and not applied stays the open one until that is answered.)
	private void On(Row r, PolState to)
	{
		Choose(r);
		if (_row == r)
		{
			Set(to);
		}
	}

	private void ReadRow()
	{
		if (_row is Row r)
		{
			try
			{
				_is = PolRules.Read(r.P, _store.View(r.Machine), Others);
				r.State = _is.State;
			}
			catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException)
			{
				_is = new PolChoice();
				Say(ex.Message, 9.0);
			}
			_draft = _is.Copy();
			_options = _is.State == PolState.Enabled ? _is : null;
			if (r is { Outside: true, Real: PolState.Enabled })
			{
				// (what the other program has chosen is the best beginning for one's own choice)
				PolChoice theirs = PolRules.Read(r.P, AppsKept.Qa ? QaReal?.Invoke(r.Machine) ?? new PolTable() : new PolRegistry(r.Machine), Others), usual = PolRules.Usual(r.P);
				foreach ((string id, object v) in theirs.Options)
				{
					usual.Options[id] = v;
				}
				_options = usual;
			}
		}
	}

	// Another state is chosen: the page shows what would be written, nothing more.
	internal void Set(PolState s)
	{
		if (_row == null || _draft.State == s)
		{
			return;
		}
		if (_draft.State == PolState.Enabled)
		{
			_options = _draft.Copy();
		}
		_draft = s == PolState.Enabled ? (_options ?? PolRules.Usual(_row.P)).Copy() : new PolChoice();
		_draft.State = s;
		Details();
		if (s == PolState.Enabled)
		{
			Action? first = _firstOption;
			Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate { first?.Invoke(); });
		}
	}

	internal void Option(string id, object? value)
	{
		if (value == null)
		{
			_draft.Options.Remove(id);
		}
		else
		{
			_draft.Options[id] = value;
		}
		Writes();
	}

	internal void Revert()
	{
		_draft = _is.Copy();
		Details();
	}

	internal void Apply() => Apply(null);

	private void Apply(Action? then)
	{
		if (_row is not Row r || !Dirty)
		{
			return;
		}
		if (PolRules.Wrong(r.P, _draft) is string wrong)
		{
			Say(wrong);
			return;
		}
		// From here on it counts as done, so that one can go on to the next policy at once. When it fails it is as before.
		PolChoice to = _draft.Copy(), before = _is;
		_is = to.Copy();
		Writes();
		Off(() => Changes.Apply(r.P, r.Machine, to, _store, Others), error =>
		{
			if (error != null)
			{
				Say("Nothing was changed. " + error, 9.0);
				if (_row == r)
				{
					_is = before;
					Writes();
				}
				return;
			}
			Again(delegate
			{
				Anew();
				Say("\"" + r.P.Title + "\" is " + WordOf(r.State).ToLowerInvariant() + ".");
			});
			then?.Invoke();
		});
	}

	// The state of the open policy is read again. What has been chosen for it in the meantime stays.
	private void Anew() => Anew(onlyNew: false);

	// onlyNew: the page is made again only when something is not as it was read before (somebody may be in the middle of a choice).
	private void Anew(bool onlyNew)
	{
		PolChoice mine = _draft, was = _is;
		bool dirty = Dirty;
		ReadRow();
		if (dirty)
		{
			_draft = mine;
			Writes();
		}
		else if (!_mine && !(onlyNew && _is.Same(was) && _row is Row r && Standing(r) == _stood))
		{
			Details();
		}
	}

	private static string RootOf(Row r) => PolRegistry.Root(r.Machine);

	private void OpenInRegistry(Row r, string? key = null, string? name = null) => RegWindow.Open(RootOf(r) + (key ?? (r.P.Key.Length > 0 ? r.P.Key : r.P.Elements.FirstOrDefault()?.Key)) + (name is { Length: > 0 } ? "\\" + name : ""));

	// ----- the page of one policy

	private TextBlock Para(string s, double size, Brush ink, bool strong = false, double above = 0.0) => new TextBlock { Text = s, FontFamily = strong ? L.Strong.FontFamily : L.Face.FontFamily, FontWeight = strong ? L.Strong.Weight : FontWeights.Normal, FontSize = size, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0.0, above, 0.0, 0.0) };

	private double Edge => Mac ? 14.0 : 12.0;

	private void Details()
	{
		_details.Children.Clear();
		_firstOption = null;
		_apply = _revert = null;
		if (_row is not Row r)
		{
			TextBlock t = Para("Choose a policy to see what it does and what it writes.", 13.0, L.Ink2);
			(t.HorizontalAlignment, t.VerticalAlignment, t.TextAlignment, t.MaxWidth) = (HorizontalAlignment.Center, VerticalAlignment.Center, TextAlignment.Center, 260.0);
			_details.Children.Add(t);
			return;
		}
		StackPanel p = new StackPanel { Margin = new Thickness(Edge, 12.0, Edge + 6.0, 18.0) };
		p.Children.Add(Para(r.P.Title, 17.0, L.Ink, strong: true));
		p.Children.Add(Para((r.Machine ? "Computer" : "User") + "  ›  " + (r.P.In?.Path ?? ""), 12.0, L.Ink2, above: 5.0));

		WrapPanel states = new WrapPanel { Margin = new Thickness(0.0, 12.0, 0.0, 0.0) };
		List<RegTick> three = new List<RegTick>();
		foreach (PolState s in new[] { PolState.NotConfigured, PolState.Enabled, PolState.Disabled })
		{
			RegTick t = new RegTick(L, WordOf(s), _draft.State == s, round: true) { Margin = new Thickness(0.0, 0.0, 20.0, 0.0) };
			t.Checked += delegate { Set(s); };
			three.Add(t);
			states.Children.Add(t);
		}
		p.Children.Add(states);
		_stood = Standing(r);
		if (_stood is string stands)
		{
			p.Children.Add(Card(Para(stands, 12.5, L.Ink)));
		}
		if (_store.Note != null)
		{
			p.Children.Add(Card(Para(_store.Note, 12.5, L.Ink)));
		}
		if (r.P.Shown.Length > 0)
		{
			StackPanel o = new StackPanel { Opacity = _draft.State == PolState.Enabled ? 1.0 : 0.5, IsHitTestVisible = _draft.State == PolState.Enabled };
			KeyboardNavigation.SetTabNavigation(o, _draft.State == PolState.Enabled ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.None);   // (not IsEnabled: some parts would be dimmed twice and could not be read)
			PolChoice shown = _draft.State == PolState.Enabled ? _draft : _options ?? PolRules.Usual(r.P);
			bool told = false;
			foreach (string s in r.P.Shown)
			{
				bool option = s[0] == '#' && int.TryParse(s.AsSpan(1), out int n) && n < r.P.Elements.Length;
				UIElement part = option ? Option(r.P.Elements[int.Parse(s.AsSpan(1))], shown, named: !told && r.P.Elements.Length > 1) : Para(s, 12.5, L.Ink2);
				// (12 between two things, 6 from a sentence to what it is about, ticks one below the other without a gap)
				bool tick = part is StackPanel { Children: [RegTick] }, above = o.Children.Count > 0 && o.Children[^1] is StackPanel { Children: [RegTick] };
				((FrameworkElement)part).Margin = new Thickness(0.0, o.Children.Count == 0 ? 0.0 : option && told ? 6.0 : tick && above ? 0.0 : tick || above ? 8.0 : 12.0, 0.0, 0.0);
				o.Children.Add(part);
				told = !option;
			}
			p.Children.Add(Head("Options"));
			p.Children.Add(o);
		}
		p.Children.Add(Head("What it writes"));
		p.Children.Add(_writes = new StackPanel());
		p.Children.Add(Head("What it does"));
		TextBox words = new TextBox { Text = r.P.Explain.Length > 0 ? r.P.Explain : "Windows gives no explanation for this policy.", IsReadOnly = true, IsReadOnlyCaretVisible = false, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent, BorderThickness = default, Padding = new Thickness(0.0), Margin = new Thickness(-2.0, 0.0, 0.0, 0.0), MinHeight = 0.0, Foreground = L.Ink, FontFamily = L.Face.FontFamily, FontSize = 13.0, SelectionBrush = L.Accent, IsTabStop = false, VerticalContentAlignment = VerticalAlignment.Top, Template = PlainText };
		TextBlock.SetLineHeight(words, 19.0);
		AutomationProperties.SetName(words, "What it does");
		p.Children.Add(words);
		p.Children.Add(Head("For"));
		p.Children.Add(Para((r.P.Supported.Length > 0 ? r.P.Supported.TrimEnd('.') + "." : "The file of this policy does not say for which Windows it is.") + (r.P.Fit == PolFit.No ? " This PC has another version, so Windows will most likely not follow it here." : ""), 13.0, L.Ink));
		p.Children.Add(Para(r.P.File + ".admx  ·  " + r.P.Name, 12.0, L.Ink2, above: 6.0));

		DockPanel all = new DockPanel();
		DockPanel foot = new DockPanel { Margin = new Thickness(Edge, 8.0, Edge, 12.0) };
		StackPanel keys = Row();
		_revert = Word("Revert", Revert);
		_apply = Word("Apply", Apply, main: true);
		keys.Children.Add(_revert);
		keys.Children.Add(_apply);
		DockPanel.SetDock(keys, Dock.Right);
		foot.Children.Add(keys);
		_wrong = Para("", 12.0, L.Ink2);
		_wrong.VerticalAlignment = VerticalAlignment.Center;
		foot.Children.Add(_wrong);
		DockPanel.SetDock(foot, Dock.Bottom);
		all.Children.Add(foot);
		// (the page goes on behind it)
		Border line = new Border { Height = 1.0, Background = L.Line, SnapsToDevicePixels = true };
		DockPanel.SetDock(line, Dock.Bottom);
		all.Children.Add(line);
		all.Children.Add(new ScrollViewer { Template = PcSettingsWindow.HubScrollViewerTemplate, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = p });
		_details.Children.Add(all);
		Writes();
	}

	private static ControlTemplate? _plainText;

	// A text that can be marked and copied and looks like any other text. (Without a scroll viewer of its own, which would take the wheel.)
	private static ControlTemplate PlainText => _plainText ??= (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" TargetType=\"TextBox\"><Decorator x:Name=\"PART_ContentHost\"/></ControlTemplate>");

	private string? _stood;   // what the page says of it

	// Where the registry says something else than the policy object.
	private string? Standing(Row r)
	{
		if (r.Outside)
		{
			return "The registry says \"" + WordOf(r.Real) + "\", but " + _store.Place + " does not. Another program or your organisation has set it. What you choose here counts from then on, unless it is set again from there.";
		}
		if (r.State != PolState.NotConfigured && r.Real != r.State && Policies(r.P.Key))
		{
			return "It is " + WordOf(r.State).ToLowerInvariant() + " in " + _store.Place + ", but the registry does not show it yet or has been changed since. Windows brings it there at the next refresh of its policies.";
		}
		return null;
	}

	private Border Card(UIElement inside) => new Border { Background = Mac ? L.Sunk : L.Pal.Card, BorderBrush = Mac ? L.Line : L.Pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = Corner(1.5), Padding = new Thickness(12.0, 9.0, 12.0, 10.0), Margin = new Thickness(0.0, 12.0, 0.0, 0.0), Child = inside };

	private CornerRadius Corner(double more = 1.0) => new CornerRadius(Kind switch { StyleKind.Mac => 7.0 * more, StyleKind.Windows11 => 5.0 * more, StyleKind.Windows7 => 2.0, _ => 0.0 });

	private TextBlock Head(string s)
	{
		TextBlock t = Para(s, 13.0, L.Ink, strong: true, above: 20.0);
		t.Margin = new Thickness(0.0, 20.0, 0.0, 7.0);
		return t;
	}

	private FilesButton Word(string word, Action act, bool main = false) => new FilesButton(L, 0, word, word, act) { Height = 28.0, Focusable = true, On = main, Margin = new Thickness(4.0, 0.0, 0.0, 0.0), VerticalAlignment = VerticalAlignment.Center };

	// ----- options

	private (Border Field, TextBox Box) Area(string name, bool lines, double high)
	{
		TextBox box = new TextBox { AcceptsReturn = lines, TextWrapping = TextWrapping.NoWrap, Background = Brushes.Transparent, BorderThickness = default, Foreground = L.Ink, CaretBrush = L.Ink, SelectionBrush = L.Accent, FontFamily = L.Face.FontFamily, FontSize = 13.0, MinHeight = 0.0, Padding = new Thickness(4.0), VerticalContentAlignment = lines ? VerticalAlignment.Top : VerticalAlignment.Center, VerticalScrollBarVisibility = lines ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = lines ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden };
		AutomationProperties.SetName(box, name);
		return (new Border { Background = L.Field, BorderBrush = L.FieldEdge, BorderThickness = new Thickness(1.0), CornerRadius = Corner(), Padding = new Thickness(4.0, 1.0, 2.0, 1.0), Height = high, Child = box }, box);
	}

	private UIElement Option(PolElement e, PolChoice c, bool named)
	{
		StackPanel p = new StackPanel();
		object? now = c.Options.GetValueOrDefault(e.Id);
		string name = e.Label.Length > 0 ? e.Label : e.Name.Length > 0 ? e.Name : e.Id;
		if (e.Kind == PolPart.Boolean)
		{
			RegTick t = new RegTick(L, name, now is true);
			t.Checked += delegate { Option(e.Id, true); };
			t.Unchecked += delegate { Option(e.Id, false); };
			_firstOption ??= delegate { t.Focus(); };
			p.Children.Add(t);
			return p;
		}
		TextBlock label = Para(name.TrimEnd(':', ' '), 12.5, L.Ink);
		label.Margin = new Thickness(0.0, 0.0, 0.0, 5.0);
		if (named || e.Label.Length > 0)
		{
			p.Children.Add(label);   // (without a word of its own it says nothing when a sentence above it does, or when it is the only one)
		}
		switch (e.Kind)
		{
		case PolPart.Decimal or PolPart.LongDecimal:
		{
			(Border f, TextBox box) = Area(name, lines: false, 32.0);
			(f.Width, f.HorizontalAlignment) = (130.0, HorizontalAlignment.Left);
			box.Text = now is ulong n ? n.ToString(CultureInfo.InvariantCulture) : "";
			box.TextChanged += delegate { Option(e.Id, ulong.TryParse(box.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out ulong to) ? to : null); };
			_firstOption ??= delegate { box.Focus(); box.SelectAll(); };
			TextBlock range = Para(e.Min.ToString("N0", CultureInfo.InvariantCulture) + " to " + e.Max.ToString("N0", CultureInfo.InvariantCulture), 12.0, L.Ink2);
			(range.VerticalAlignment, range.Margin) = (VerticalAlignment.Center, new Thickness(10.0, 0.0, 0.0, 0.0));
			StackPanel row = Row(f, range);
			p.Children.Add(row);
			break;
		}
		case PolPart.Text:
		{
			(Border f, TextBox box) = Area(name, lines: false, 32.0);
			box.Text = now as string ?? "";
			if (e.MaxLength > 0)
			{
				box.MaxLength = e.MaxLength;
			}
			box.TextChanged += delegate { Option(e.Id, box.Text); };
			_firstOption ??= delegate { box.Focus(); box.SelectAll(); };
			p.Children.Add(f);
			break;
		}
		case PolPart.Enum:
		{
			FilesButton b = null!;
			string Chosen() => c.Options.GetValueOrDefault(e.Id) is int i && i < e.Items.Length ? e.Items[i].Title : "Choose…";
			b = new FilesButton(L, 0, Chosen(), name, delegate
			{
				Below(Menu(e.Items.Select((it, i) => (object)TaskbarContextMenu.Check(it.Title.Length > 110 ? it.Title.Substring(0, 110) + "…" : it.Title, _draft.Options.GetValueOrDefault(e.Id) is int at && at == i, _ =>
				{
					Option(e.Id, i);
					if (b.IsLoaded)
					{
						b.Shows(0, e.Items[i].Title);
					}
					else
					{
						Details();   // (the page was made again while the menu was open)
					}
				})).ToArray()), b);
			}, menu: true) { Height = 30.0, Focusable = true, HorizontalAlignment = HorizontalAlignment.Left };
			Border f = new Border { Background = L.Field, BorderBrush = L.FieldEdge, BorderThickness = new Thickness(1.0), CornerRadius = Corner(), HorizontalAlignment = HorizontalAlignment.Left, Child = b };
			_firstOption ??= delegate { b.Focus(); };
			p.Children.Add(f);
			break;
		}
		case PolPart.List when e.Explicit: p.Children.Add(Pairs(e, now as List<(string, string)> ?? new List<(string, string)>())); break;
		default:
		{
			(Border f, TextBox box) = Area(name, lines: true, 96.0);
			box.Text = string.Join("\r\n", now as string[] ?? Array.Empty<string>());
			box.TextChanged += delegate { Option(e.Id, box.Text.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray()); };
			_firstOption ??= delegate { box.Focus(); };
			p.Children.Add(f);
			p.Children.Add(Para("One on each line.", 12.0, L.Ink2, above: 5.0));
			break;
		}
		}
		return p;
	}

	// A list in which each line has a name and a value.
	private UIElement Pairs(PolElement e, List<(string Name, string Value)> had)
	{
		StackPanel all = new StackPanel();
		List<(TextBox Name, TextBox Value, Grid Row)> rows = new List<(TextBox, TextBox, Grid)>();
		void Tell() => Option(e.Id, rows.Where(r => r.Name.Text.Length + r.Value.Text.Length > 0).Select(r => (r.Name.Text.Trim(), r.Value.Text)).ToList());
		void Add(string name, string value, bool focus)
		{
			Grid g = new Grid { Margin = new Thickness(0.0, 0.0, 0.0, 5.0) };
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3.0, GridUnitType.Star) });
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.0, GridUnitType.Star) });
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			(Border a, TextBox one) = Area("Name", lines: false, 30.0);
			(Border b, TextBox two) = Area("Value", lines: false, 30.0);
			(one.Text, two.Text, b.Margin) = (name, value, new Thickness(5.0, 0.0, 0.0, 0.0));
			(TextBox, TextBox, Grid) row = (one, two, g);
			FilesButton away = new FilesButton(L, 0xE711, "", "Remove this line", delegate
			{
				rows.Remove(row);
				all.Children.Remove(g);
				Tell();
			}) { Height = 28.0, SignSize = 10.0, Margin = new Thickness(3.0, 0.0, 0.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
			Grid.SetColumn(b, 1);
			Grid.SetColumn(away, 2);
			g.Children.Add(a);
			g.Children.Add(b);
			g.Children.Add(away);
			rows.Add(row);
			all.Children.Insert(Math.Max(0, all.Children.Count - 1), g);
			one.TextChanged += delegate { Tell(); };
			two.TextChanged += delegate { Tell(); };
			if (focus)
			{
				one.Focus();
			}
			_firstOption ??= delegate { one.Focus(); };
		}
		all.Children.Add(new FilesButton(L, 0xE710, "Add a line", "Add a line", delegate { Add("", "", focus: true); }) { Height = 28.0, Focusable = true, HorizontalAlignment = HorizontalAlignment.Left });
		foreach ((string n, string v) in had)
		{
			Add(n, v, focus: false);
		}
		if (had.Count == 0)
		{
			Add("", "", focus: false);
		}
		return all;
	}

	// ----- what it writes

	private void Writes()
	{
		if (_row is not Row r || _apply == null)
		{
			return;
		}
		_writes.Children.Clear();
		PolChoice on = (_draft.State == PolState.Enabled ? _draft : _options ?? PolRules.Usual(r.P)).Copy();
		on.State = PolState.Enabled;
		_writes.Children.Add(Block(r, "Enabled", on));
		_writes.Children.Add(Block(r, "Disabled", new PolChoice { State = PolState.Disabled }));
		string? wrong = PolRules.Wrong(r.P, _draft);
		_apply.IsEnabled = Dirty && wrong == null;
		_revert!.IsEnabled = Dirty;
		bool alike = _draft.State == PolState.Enabled && PolRules.Wanted(r.P, _draft).SequenceEqual(PolRules.Wanted(r.P, new PolChoice { State = PolState.Disabled }), Alike.It);
		_wrong!.Text = !Dirty ? "" : wrong ?? (alike ? "With these options it writes the same as Disabled." : null) ?? (_draft.State == PolState.NotConfigured ? "What it wrote is taken away again." : WordOf(_draft.State) + " is written when you press Apply.");
	}

	private sealed class Alike : IEqualityComparer<PolEntry>
	{
		internal static readonly Alike It = new Alike();

		public bool Equals(PolEntry a, PolEntry b) => a.Key.Equals(b.Key, StringComparison.OrdinalIgnoreCase) && a.Value.Name.Equals(b.Value.Name, StringComparison.OrdinalIgnoreCase) && a.Value.Same(b.Value);

		public int GetHashCode(PolEntry e) => e.Value.Name.Length;
	}

	private UIElement Block(Row r, string word, PolChoice c)
	{
		List<PolEntry> all = PolRules.Wanted(r.P, c);
		bool chosen = _draft.State == c.State;
		StackPanel p = new StackPanel();
		DockPanel head = new DockPanel { Height = 28.0 };
		FilesButton copy = null!;
		copy = new FilesButton(L, 0xE8C8, "", "Copy what \"" + word + "\" writes", delegate { Below(CopyMenu(r, all), copy); }) { Height = 28.0, SignSize = 12.0 };
		FilesButton open = new FilesButton(L, 0xE8A7, "", "Open in Registry", delegate { OpenInRegistry(r, all.FirstOrDefault().Key, all.Count > 0 ? PolRules.Plain(all[0].Value.Name) : null); }) { Height = 28.0, SignSize = 12.0 };
		DockPanel.SetDock(open, Dock.Right);
		DockPanel.SetDock(copy, Dock.Right);
		head.Children.Add(open);
		head.Children.Add(copy);
		TextBlock t = Para(word, 12.5, chosen ? L.Ink : L.Ink2, strong: chosen);
		t.VerticalAlignment = VerticalAlignment.Center;
		head.Children.Add(t);
		p.Children.Add(head);
		if (all.Count == 0)
		{
			p.Children.Add(Para("Nothing.", 12.5, L.Ink2));
		}
		string last = "";
		foreach (PolEntry e in all.Take(60))
		{
			if (!e.Key.Equals(last, StringComparison.OrdinalIgnoreCase))
			{
				p.Children.Add(Para(Soft((r.Machine ? "HKLM\\" : "HKCU\\") + e.Key), 12.0, L.Ink2, above: last.Length > 0 ? 8.0 : 1.0));
				last = e.Key;
			}
			Grid g = new Grid { Margin = new Thickness(0.0, 4.0, 0.0, 0.0) };
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
			(string name, string data) = Line(e.Value);
			TextBlock a = Para(Soft(name), 12.5, L.Ink), b = Para(Soft(data), 12.5, L.Ink);
			b.Margin = new Thickness(10.0, 0.0, 0.0, 0.0);
			Grid.SetColumn(b, 1);
			g.Children.Add(a);
			g.Children.Add(b);
			p.Children.Add(g);
		}
		if (all.Count > 60)
		{
			p.Children.Add(Para("and " + RegText.Many(all.Count - 60, "value", "values") + " more", 12.0, L.Ink2, above: 5.0));
		}
		Border card = Card(p);
		card.Margin = new Thickness(0.0, 2.0, 0.0, 6.0);
		card.Padding = new Thickness(12.0, 4.0, 8.0, 11.0);
		card.Opacity = chosen || _draft.State == PolState.NotConfigured ? 1.0 : 0.72;
		return card;
	}

	// (long names without a space may be broken behind \ and between words written together)
	private static string Soft(string s)
	{
		StringBuilder b = new StringBuilder(s.Length + 16);
		for (int i = 0; i < s.Length; i++)
		{
			if (i > 0 && char.IsUpper(s[i]) && char.IsLower(s[i - 1]))
			{
				b.Append('\u200B');
			}
			b.Append(s[i]);
			if (s[i] is '\\' or '/' or '_' or '.')
			{
				b.Append('\u200B');
			}
		}
		return b.ToString();
	}

	private static (string Name, string Data) Line(RegVal v) => v.Name.Equals(PolRules.AllGone, StringComparison.OrdinalIgnoreCase) ? ("All other values", "are deleted") : v.Name.StartsWith(PolRules.Del, StringComparison.OrdinalIgnoreCase) ? (PolRules.Plain(v.Name), "is deleted") : (PolRules.Plain(v.Name), RegText.TypeName(v.Type) + "  " + RegText.Show(v, 300));

	internal static string AsText(Row r, List<PolEntry> all)
	{
		StringBuilder b = new StringBuilder();
		foreach (IGrouping<string, PolEntry> k in all.GroupBy(e => e.Key, StringComparer.OrdinalIgnoreCase))
		{
			b.Append(RootOf(r)).Append(k.Key).Append("\r\n");
			foreach (PolEntry e in k)
			{
				(string name, string data) = Line(e.Value);
				b.Append("  ").Append(name).Append("  ").Append(data).Append("\r\n");
			}
		}
		return b.ToString();
	}

	internal static string AsReg(Row r, List<PolEntry> all)
	{
		StringBuilder b = new StringBuilder("Windows Registry Editor Version 5.00\r\n\r\n");
		foreach (IGrouping<string, PolEntry> k in all.GroupBy(e => e.Key, StringComparer.OrdinalIgnoreCase))
		{
			// (a file cannot empty a key without taking it away first)
			if (k.Any(e => e.Value.Name == PolRules.AllGone))
			{
				b.Append("[-").Append(RootOf(r)).Append(k.Key).Append("]\r\n\r\n");
			}
			b.Append('[').Append(RootOf(r)).Append(k.Key).Append("]\r\n");
			foreach (PolEntry e in k.Where(e => e.Value.Name != PolRules.AllGone))
			{
				b.Append(e.Value.Name.StartsWith(PolRules.Del, StringComparison.OrdinalIgnoreCase) ? "\"" + PolRules.Plain(e.Value.Name).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"=-\r\n" : RegFile.Line(e.Value with { Name = PolRules.Plain(e.Value.Name) }));
			}
			b.Append("\r\n");
		}
		return b.ToString();
	}

	private ContextMenu CopyMenu(Row r, List<PolEntry> all) => Menu(TaskbarContextMenu.Leaf("Copy as text", delegate { CopyText(AsText(r, all)); }), TaskbarContextMenu.Leaf("Copy as a .reg file", delegate { CopyText(AsReg(r, all)); }),
		TaskbarContextMenu.Leaf("Copy the key", delegate { CopyText(RootOf(r) + (all.Count > 0 ? all[0].Key : r.P.Key)); }));

	// ----- what was changed here

	private enum M { When, Policy, Side, From, To, Back }

	private bool _mine;

	private RegSheet? _mineList;

	private ListSource<PolChanges.Change>? _mineRows;

	private FrameworkElement? _minePage;

	private void Page(bool mine)
	{
		_mine = mine;
		if (_minePage != null)
		{
			Host.Children.Remove(_minePage);
			_minePage = null;
		}
		foreach (UIElement e in Host.Children)
		{
			e.Visibility = mine ? Visibility.Hidden : Visibility.Visible;
		}
		Marks();
		if (!mine)
		{
			_mineList = null;
			Details();
			return;
		}
		_mineRows = new ListSource<PolChanges.Change>((c, k) => (M)k switch
		{
			M.When => c.When.ToString(c.When.Date == DateTime.Today ? "'Today' HH:mm" : c.When.Year == DateTime.Today.Year ? "d MMM, HH:mm" : "d MMM yyyy, HH:mm", CultureInfo.InvariantCulture),
			M.Policy => c.Title, M.Side => c.Machine ? "Computer" : "User", M.From => WordOf(c.From), M.To => WordOf(c.To) + (c.Undone ? "  (undone)" : c.From == c.To ? ", other options" : ""), _ => c.Undone ? "Do again" : "Undo"
		}, c => c.Id) { Tones = (c, k) => c.Undone || k is (int)M.When or (int)M.Side ? SheetTone.Quiet : SheetTone.Ink };
		_mineList = new RegSheet(L, _mineRows, new[] { new SheetColumn(M.When, "When", 130.0), new SheetColumn(M.Policy, "Policy", 300.0, stretch: true), new SheetColumn(M.Side, "For", 86.0), new SheetColumn(M.From, "Before", 124.0), new SheetColumn(M.To, "After", 196.0), new SheetColumn(M.Back, "", 92.0, group: RegSheet.Link) }, "My changes") { InOrder = true, Nothing = "Nothing has been changed here yet. Every change will stand in this list and can be undone." };
		_mineList.Linked = r => Turn(_mineRows.Rows[r].Id);
		_mineList.Opened = r =>
		{
			PolChanges.Change c = _mineRows.Rows[r];
			if (_book?.Find(c.Policy) is Policy p && _rows.TryGetValue((c.Machine ? "M" : "U") + p.Id, out Row? row))
			{
				Page(false);
				Choose(row);
				Reveal(p);
			}
		};
		DockPanel all = new DockPanel();
		DockPanel head = new DockPanel { Height = 40.0, Margin = new Thickness(Edge, 0.0, 10.0, 0.0) };
		StackPanel right = Row(Word("Put all back…", PutAllBack), Word("Done", delegate { Page(false); _list.Keys.Focus(); }, main: true));
		DockPanel.SetDock(right, Dock.Right);
		head.Children.Add(right);
		head.Children.Add(Text("My changes", 13.0, L.Ink, strong: true));
		DockPanel.SetDock(head, Dock.Top);
		all.Children.Add(head);
		all.Children.Add(_mineList);
		Grid.SetColumnSpan(all, 3);
		_minePage = all;
		Host.Children.Add(all);
		MineAgain();
	}

	private void MineAgain() => Off(() => Changes.All, all =>
	{
		all.Reverse();
		_mineRows?.Set(all);
		_mineList?.Forget();
		_mineList?.Refresh();
	});

	internal void Turn(long id, bool anyway = false) => Off(() => Changes.Turn(id, _store, i => _book?.Find(i), anyway), a => Answered(a, () => Turn(id, anyway: true)));

	internal void PutAllBack()
	{
		Off(() => Changes.All.Count(c => !c.Undone), n =>
		{
			if (n == 0)
			{
				Say("Nothing of what was changed here stands any more.");
				return;
			}
			Ask("Put back " + (n == 1 ? "the change" : "all " + n + " changes") + " made here? Every policy gets the state it had before.", ("Put back", () => AllBack(false)));
		});
	}

	private void AllBack(bool anyway) => Off(() => Changes.AllBack(_store, i => _book?.Find(i), anyway), a => Answered(a, () => AllBack(true)));

	private void Answered(PolChanges.Answer a, Action anyway)
	{
		if (a.Error != null)
		{
			Say("Nothing was changed. " + a.Error, 9.0);
			return;
		}
		if (a.Conflict != null)
		{
			if (a.Later)
			{
				Ask("\"" + a.Conflict + "\" was changed here again after that. Take those changes back with it?", ("Take them back", anyway));
				return;
			}
			Ask("Something else has changed \"" + a.Conflict + "\" since. Write the earlier state over it?", ("Write it", anyway));
			return;
		}
		Again(delegate
		{
			Anew();
			if (_mine)
			{
				MineAgain();
			}
		});
	}

	// ----- for the tests

	internal Row? QaRow => _row;

	internal PolChoice QaDraft => _draft;

	internal bool QaDirty => Dirty;

	internal bool QaMay => _apply?.IsEnabled == true;

	internal PolChanges QaChanges => Changes;

	internal void QaPage(bool mine) => Page(mine);

	internal void QaOnly(bool set, bool fit)
	{
		(_onlySet, _onlyFit) = (set, fit);
		Fitted();
		Refilter();
	}

	internal void QaIn(PolCategory? c)
	{
		_in = c;
		Fitted();
		Refilter();
	}

	internal Row? QaFind(string name, bool machine) => _rows.Values.FirstOrDefault(r => r.Machine == machine && r.P.Name == name);

	internal void QaReveal(Row r)
	{
		Choose(r);
		Reveal(r.P);
	}
}
