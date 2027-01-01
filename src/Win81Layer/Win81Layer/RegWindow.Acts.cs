#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// What can be done with keys and values: the menus, the page on which a value is changed, deleting, renaming, files.
internal sealed partial class RegWindow
{
	// ----- menus

	private object[] NewItems() => new object[] { TaskbarContextMenu.Leaf("Key", 0xE8B7, NewKey), TaskbarContextMenu.Sep() }
		.Concat(RegText.Types.Select(t => (object)TaskbarContextMenu.Leaf(t.Word, delegate { NewValue(t.Type); }))).ToArray();

	private ContextMenu KeyMenu()
	{
		string p = _path;
		bool fixed_ = RegKeys.Fixed(p);
		List<(DateTime When, string File)> kept = Remembered(p);
		List<object> compare = new List<object> { TaskbarContextMenu.Leaf("Remember how it is now", Remember) };
		compare.AddRange(kept.Take(8).Select(k => (object)TaskbarContextMenu.Leaf("With " + When(k.When), delegate { CompareWith(k.File, k.When); })));
		compare.Add(TaskbarContextMenu.Sep());
		compare.Add(TaskbarContextMenu.Leaf("With another key…", delegate { Show("other"); }));
		compare.Add(TaskbarContextMenu.Leaf("With a .reg file…", CompareWithFile));
		return Menu(TaskbarContextMenu.Leaf("Open in a new window", 0xE78B, NewWindow), TaskbarContextMenu.Sub("New", 0xE710, NewItems()), TaskbarContextMenu.Leaf("Rename", RenameKey, !fixed_), TaskbarContextMenu.Leaf("Delete…", DeleteKey, !fixed_), TaskbarContextMenu.Sep(),
			TaskbarContextMenu.Leaf("Search in it…", 0xE721, delegate { _query.Here = true; Show("search"); }), TaskbarContextMenu.Sub("Compare", compare.ToArray()), TaskbarContextMenu.Sep(),
			TaskbarContextMenu.Leaf("Who may change it", 0xE72E, delegate { Show("rights"); }), TaskbarContextMenu.Leaf("Export…", ExportKey), TaskbarContextMenu.Leaf("Import…", AskImport), TaskbarContextMenu.Sep(),
			TaskbarContextMenu.Sub("Copy", TaskbarContextMenu.Leaf("Name", delegate { CopyText(RegKeys.NameOf(p)); }), TaskbarContextMenu.Leaf("Address", delegate { CopyText(p); }), TaskbarContextMenu.Leaf("Short address", delegate { CopyText(RegKeys.Short(p)); }),
				TaskbarContextMenu.Leaf("As a command for reg.exe", delegate { CopyKeyAs(p, powerShell: false); }), TaskbarContextMenu.Leaf("As a command for PowerShell", delegate { CopyKeyAs(p, powerShell: true); })),
			TaskbarContextMenu.Leaf(_places.Rows.Contains(p) ? "Remove from the favourites" : "Add to the favourites", 0xE734, delegate { Favourite(p); }));
	}

	private ContextMenu ValueMenu()
	{
		List<RegVal> picked = Picked();
		object fresh = TaskbarContextMenu.Sub("New", 0xE710, NewItems());
		if (_list.Focused == null || _values.One(_list.Focused) is not RegVal one)
		{
			return Menu(fresh, TaskbarContextMenu.Leaf("Refresh", 0xE72C, delegate { Load(again: false); }));
		}
		bool named = one.Name.Length > 0;
		return Menu(TaskbarContextMenu.Leaf("Change…", 0xE70F, EditValue), TaskbarContextMenu.Leaf("Rename", RenameValue, named && picked.Count == 1), TaskbarContextMenu.Leaf(picked.Count > 1 ? "Delete " + picked.Count + " values…" : "Delete…", DeleteValues, picked.Count > 0),
			TaskbarContextMenu.Sep(),
			TaskbarContextMenu.Sub("Copy", TaskbarContextMenu.Leaf("Name", delegate { CopyText(one.Name); }), TaskbarContextMenu.Leaf("Data", delegate { CopyText(DataOf(one)); }), TaskbarContextMenu.Leaf("Address and name", delegate { CopyText(_path + "\\" + RegText.NameOf(one.Name)); }),
				TaskbarContextMenu.Sep(), TaskbarContextMenu.Leaf("As a command for reg.exe", delegate { CopyAs("reg"); }), TaskbarContextMenu.Leaf("As a command for PowerShell", delegate { CopyAs("ps"); }), TaskbarContextMenu.Leaf("As a .reg file", delegate { CopyAs("file"); })),
			TaskbarContextMenu.Leaf(picked.Count > 1 ? "Export " + picked.Count + " values…" : "Export…", ExportValues, picked.Count > 0), TaskbarContextMenu.Sep(), fresh);
	}

	private ContextMenu MoreMenu() => Menu(TaskbarContextMenu.Leaf("Import…", 0xE8B5, AskImport), TaskbarContextMenu.Leaf("Export this key…", 0xEDE1, ExportKey), TaskbarContextMenu.Sep(),
		TaskbarContextMenu.Leaf("Remember how this key is now", Remember), TaskbarContextMenu.Leaf("Compare with another key…", delegate { Show("other"); }), TaskbarContextMenu.Leaf("Compare with a .reg file…", CompareWithFile), TaskbarContextMenu.Sep(),
		TaskbarContextMenu.Leaf(_places.Rows.Contains(_path) ? "Remove from the favourites" : "Add to the favourites", 0xE734, delegate { Favourite(_path); }),
		TaskbarContextMenu.Leaf("Who may change this key", 0xE72E, delegate { Show("rights"); }), TaskbarContextMenu.Leaf("Refresh", 0xE72C, delegate { Load(again: false); _tree.Again(_path); }), TaskbarContextMenu.Leaf("Another window", 0xE78B, NewWindow));

	private void NewWindow() => new RegWindow(_path).Present();

	private ContextMenu FavouriteMenu() => _favs.Focused is string p ? Menu(TaskbarContextMenu.Leaf("Open", delegate { Visit(p); }), TaskbarContextMenu.Leaf("Open in a new window", delegate { new RegWindow(p).Present(); }), TaskbarContextMenu.Leaf("Rename…", delegate { CallIt(p); }), TaskbarContextMenu.Leaf("Copy the address", delegate { CopyText(p); }), TaskbarContextMenu.Leaf("Move up", delegate { MoveUp(p); }, _places.IndexOf(p) > 0), TaskbarContextMenu.Sep(), TaskbarContextMenu.Leaf("Remove", delegate { Favourite(p); })) : Menu();

	private void Favourite(string p)
	{
		List<string> all = _places.Rows.ToList();
		if (!all.Remove(p))
		{
			all.Add(p);
		}
		KeepFavourites(all);
	}

	// A favourite can have a name of its own; an empty one gives it that of its key again.
	private void CallIt(string p)
	{
		if (_places.IndexOf(p) is int row and >= 0)
		{
			_favs.Edit(row, _names.GetValueOrDefault(p) ?? RegKeys.NameOf(p), name => Call(p, name));
		}
	}

	internal void Call(string p, string name)
	{
		name = name.Trim().Replace(Between, ' ').Replace(Is, ' ');
		if (name.Length == 0 || name == RegKeys.NameOf(p))
		{
			_names.Remove(p);
		}
		else
		{
			_names[p] = name;
		}
		KeepFavourites(_places.Rows.ToList());
	}

	private void MoveUp(string p)
	{
		List<string> all = _places.Rows.ToList();
		int at = all.IndexOf(p);
		if (at > 0)
		{
			all.RemoveAt(at);
			all.Insert(at - 1, p);
			KeepFavourites(all);
		}
	}

	private void KeepFavourites(List<string> all)
	{
		_places.Set(all);
		Keep("favourites", string.Join(Between, all));
		Keep("favourites.names", string.Join(Between, _names.Where(n => all.Contains(n.Key)).Select(n => n.Key + Is + n.Value)) is { Length: > 0 } named ? named : null);
		FavouritesFit();
		_favs.Select(all.Contains(_path) ? _path : null, show: true, tell: false);
	}

	private static string DataOf(RegVal v) => v.Type switch
	{
		RegVal.Multi => string.Join("\r\n", RegText.Lines(v.Data)),
		_ when RegText.IsText(v.Type) => RegText.Str(v.Data),
		_ when RegText.Number(v) is ulong n => n.ToString(),
		_ => RegText.Hex(v.Data)
	};

	// The values that are marked and really there.
	private List<RegVal> Picked() => _list.Picked.Select(k => _values.One(k)).Where(v => v != null && v != Unset).Select(v => v!).ToList();

	internal void CopyAs(string how)
	{
		List<RegVal> all = Picked();
		if (how == "file")
		{
			StringBuilder b = new StringBuilder("Windows Registry Editor Version 5.00\r\n\r\n[" + _path + "]\r\n");
			all.ForEach(v => b.Append(RegFile.Line(v)));
			CopyText(b.Append("\r\n").ToString());
			return;
		}
		bool powerShell = how == "ps";
		List<string?> lines = all.ConvertAll(v => powerShell ? RegText.PowerShell(_path, v) : RegText.RegExe(_path, v));
		if (lines.Contains(null))
		{
			Say((powerShell ? "A command for PowerShell" : "A line for reg.exe") + " cannot hold " + (all.Count == 1 ? "this data" : "the data of all of them") + "." + Elsewhere(_path, all, powerShell), 7.0);
			lines.RemoveAll(l => l == null);
		}
		if (lines.Count > 0)
		{
			CopyText(string.Join("\r\n", lines));
		}
	}

	private void CopyKeyAs(string path, bool powerShell)
	{
		if ((powerShell ? RegText.PowerShell(path, null) : RegText.RegExe(path, null)) is string line)
		{
			CopyText(line);
		}
		else
		{
			Say((powerShell ? "A command for PowerShell" : "A line for reg.exe") + " cannot hold this name." + Elsewhere(path, new List<RegVal>(), powerShell));
		}
	}

	// What can hold that which such a command cannot. (A text in a .reg file always ends at its first zero, as Windows has it.)
	private static string Elsewhere(string path, List<RegVal> all, bool powerShell) => !powerShell && RegText.PowerShell(path, null) != null && all.TrueForAll(v => RegText.PowerShell(path, v) != null) ? " The command for PowerShell can."
		: all.TrueForAll(v => v.Type != RegVal.Sz || RegVal.Of(v.Name, RegText.Str(v.Data)).Same(v)) ? " A .reg file can." : "";

	// ----- changing a value

	private sealed class Draft
	{
		internal string Path = "";

		internal string Name = "";

		internal RegVal? Old;       // null: a new one

		internal RegVal Now = Unset;

		internal RegVal First = Unset;   // what the page began with

		internal bool Key;            // a new key

		internal bool Default;        // the value without a name gets its data: there is no name to ask for

		internal bool Bad;            // what stands in the field is no number

		internal bool Typed => Bad || Old == null && !Default && Name.Length > 0 || !First.Same(Now);
	}

	private Draft? _draft;

	private RegHex? _hex;

	private FilesButton? _save;

	private Action? _first;   // puts the keyboard where one begins

	internal void EditValue()
	{
		if (_list.Focused == null || _values.One(_list.Focused) is not RegVal v)
		{
			return;
		}
		_draft = new Draft { Path = _path, Name = v.Name, Old = v == Unset ? null : v, Default = v.Name.Length == 0, Now = v == Unset ? RegVal.Of("", "") : v };
		_draft.First = _draft.Now;
		Show("edit");
	}

	internal void NewValue(uint type)
	{
		_draft = new Draft { Path = _path, Now = RegText.As(RegVal.Of("", ""), type) };
		_draft.First = _draft.Now;
		Show("edit");
	}

	internal void NewKey()
	{
		_draft = new Draft { Path = _path, Key = true };
		Show("edit");
	}

	private void Becomes(RegVal v)
	{
		_draft!.Now = v;
		_draft.Bad = false;
		SaveMay();
	}

	private void SaveMay()
	{
		if (_save != null && _draft is Draft d)
		{
			_save.IsEnabled = !d.Bad && (d.Key ? d.Name.Length > 0 && !d.Name.Contains('\\') : d.Old == null ? d.Default || d.Name.Length > 0 : !d.Old.Same(d.Now));
		}
	}

	private TextBlock Small(string s) => new TextBlock { Text = s, FontFamily = L.Face.FontFamily, FontSize = 12.0, Foreground = L.Ink2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0.0, 7.0, 0.0, 0.0) };

	// A field of several lines.
	private (Border Field, TextBox Box) Area(string name, bool lines)
	{
		TextBox box = new TextBox { AcceptsReturn = lines, TextWrapping = lines ? TextWrapping.NoWrap : TextWrapping.Wrap, Background = Brushes.Transparent, BorderThickness = default, Foreground = L.Ink, CaretBrush = L.Ink, SelectionBrush = L.Accent, FontFamily = L.Face.FontFamily, FontSize = 13.0, MinHeight = 0.0, Padding = new Thickness(4.0, 4.0, 4.0, 4.0), VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = lines ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled };
		AutomationProperties.SetName(box, name);
		return (Framed(box), box);
	}

	private Border Framed(UIElement inside) => new Border { Background = L.Field, BorderBrush = L.FieldEdge, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(Kind switch { StyleKind.Mac => 9.0, StyleKind.Windows11 => 5.0, StyleKind.Windows7 => 2.0, _ => 0.0 }), Padding = new Thickness(4.0, 2.0, 2.0, 2.0), Child = inside };

	private (UIElement Field, TextBox Box) Labelled(string word, double width)
	{
		(Grid field, TextBox box) = Field("", width, lens: false);
		AutomationProperties.SetName(box, word);
		field.HorizontalAlignment = HorizontalAlignment.Left;
		StackPanel p = new StackPanel { Margin = new Thickness(0.0, 0.0, 14.0, 0.0) };
		TextBlock t = Text(word, 12.0, L.Ink2);
		t.Margin = new Thickness(1.0, 0.0, 0.0, 5.0);
		p.Children.Add(t);
		p.Children.Add(field);
		return (p, box);
	}

	private void EditPage(DockPanel body)
	{
		Draft d = _draft ??= new Draft { Path = _path, Key = true };
		_hex = null;
		_first = null;
		StackPanel keys = Row();
		keys.HorizontalAlignment = HorizontalAlignment.Right;
		keys.Margin = new Thickness(0.0, 10.0, 0.0, 12.0);
		_save = Word(d.Key || d.Old == null ? "Create" : "Save", Save, main: true);
		keys.Children.Add(Word("Cancel", delegate { Show(""); _list.Keys.Focus(); }));
		keys.Children.Add(_save);
		DockPanel.SetDock(keys, Dock.Bottom);
		body.Children.Add(keys);
		if (d.Key || d.Old == null && !d.Default)
		{
			(UIElement named, TextBox name) = Labelled(d.Key ? "Name of the new key in " + RegKeys.Short(d.Path) : "Name", d.Key ? 420.0 : 300.0);
			((FrameworkElement)named).HorizontalAlignment = HorizontalAlignment.Left;
			((FrameworkElement)named).Margin = new Thickness(0.0, 0.0, 0.0, 10.0);
			name.Text = d.Name;
			name.TextChanged += delegate
			{
				d.Name = name.Text;
				SaveMay();
			};
			name.KeyDown += EnterSaves;
			DockPanel.SetDock(named, Dock.Top);
			body.Children.Add(named);
			_first = delegate { name.Focus(); };
		}
		if (d.Key)
		{
			SaveMay();
			body.Children.Add(new Border());
			return;
		}
		UIElement inside;
		switch (d.Now.Type)
		{
		case RegVal.Sz or RegVal.Expand or RegVal.Multi:
			bool lines = d.Now.Type == RegVal.Multi;
			(Border field, TextBox box) = Area("Data", lines);
			box.Text = lines ? string.Join("\r\n", RegText.Lines(d.Now.Data)) : RegText.Str(d.Now.Data);
			DockPanel p = new DockPanel();
			TextBlock word = Small(lines ? "One entry on each line. Empty lines are left out." : "");
			void Tells()
			{
				if (d.Now.Type == RegVal.Expand)
				{
					word.Text = "Programs read: " + Environment.ExpandEnvironmentVariables(box.Text);
				}
			}
			Tells();
			box.TextChanged += delegate
			{
				Becomes(lines ? RegVal.Of(d.Name, box.Text.Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Length > 0)) : RegVal.Of(d.Name, box.Text, d.Now.Type));
				Tells();
			};
			if (!lines)
			{
				box.KeyDown += EnterSaves;
			}
			if (d.Now.Type != RegVal.Sz)
			{
				DockPanel.SetDock(word, Dock.Bottom);
				p.Children.Add(word);
			}
			p.Children.Add(field);
			_first ??= delegate { box.Focus(); box.SelectAll(); };
			inside = p;
			break;
		case RegVal.Dword or RegVal.Qword when RegText.Number(d.Now) is ulong n:
			bool wide = d.Now.Type == RegVal.Qword;
			ulong most = wide ? ulong.MaxValue : uint.MaxValue;
			(UIElement one, TextBox dec) = Labelled("Decimal", 220.0);
			(UIElement two, TextBox hex) = Labelled("Hexadecimal", 220.0);
			TextBlock bits = Small("");
			bool busy = false;
			void Set(ulong? to, TextBox? from)
			{
				busy = true;
				d.Bad = to == null || to > most;
				if (!d.Bad)
				{
					if (from != dec)
					{
						dec.Text = to!.Value.ToString(CultureInfo.InvariantCulture);
					}
					if (from != hex)
					{
						hex.Text = "0x" + to!.Value.ToString(wide ? "x16" : "x8");
					}
					Becomes(wide ? RegVal.Of(d.Name, to!.Value) : RegVal.Of(d.Name, (uint)to!.Value));
					List<int> on = Enumerable.Range(0, wide ? 64 : 32).Where(i => (to.Value >> i & 1UL) != 0UL).ToList();
					long signed = wide ? unchecked((long)to.Value) : unchecked((int)(uint)to.Value);
					bits.Text = (on.Count == 0 ? "No bit is set." : on.Count == (wide ? 64 : 32) ? "All bits are set." : (on.Count == 1 ? "Bit " : "Bits ") + string.Join(", ", on) + (on.Count == 1 ? " is set." : " are set.")) + (signed < 0L ? "  Read with a sign: " + signed + "." : "");
				}
				else
				{
					bits.Text = to == null ? "This is no number." : "This is too large for " + (wide ? "64" : "32") + " bits: at most " + most.ToString(CultureInfo.InvariantCulture) + ".";
					SaveMay();
				}
				busy = false;
			}
			dec.TextChanged += delegate { if (!busy) { Set(RegText.Typed(dec.Text, hex: false, wide), dec); } };
			hex.TextChanged += delegate { if (!busy) { Set(RegText.Typed(hex.Text, hex: true), hex); } };
			dec.KeyDown += EnterSaves;
			hex.KeyDown += EnterSaves;
			StackPanel both = new StackPanel();
			both.Children.Add(Row(one, two));
			both.Children.Add(bits);
			Set(n, null);
			_first ??= delegate { dec.Focus(); dec.SelectAll(); };
			inside = both;
			break;
		default:
			_hex = new RegHex(L) { Data = d.Now.Data, CopyTo = CopyText, PasteFrom = () => AppsKept.Qa ? "" : Clipboard.ContainsText() ? Clipboard.GetText() : "" };
			RegHex board = _hex;
			DockPanel q = new DockPanel();
			TextBlock where = Small("");
			void Where() => where.Text = RegText.Size(board.Length) + "  ·  " + board.Where + "  ·  Ctrl+Tab: numbers or letters, Insert: make room";
			Where();
			board.Changed = delegate
			{
				if (!d.Now.Data.AsSpan().SequenceEqual(board.Data))
				{
					Becomes(new RegVal(d.Name, d.Now.Type, board.Data));
				}
				Where();
			};
			DockPanel.SetDock(where, Dock.Bottom);
			q.Children.Add(where);
			Border frame = Framed(board);
			frame.Padding = new Thickness(0.0, 4.0, 0.0, 4.0);
			q.Children.Add(frame);
			_first ??= delegate { board.Keys.Focus(); };
			inside = q;
			break;
		}
		body.Children.Add(inside);
		SaveMay();
	}

	private void EnterSaves(object sender, KeyEventArgs e)
	{
		if (e.Key == Key.Enter)
		{
			e.Handled = true;
			Save();
		}
	}

	private ContextMenu TypeMenu() => Menu(RegText.Types.Select(t => (object)TaskbarContextMenu.Check(t.Name + "  ·  " + t.Word, _draft?.Now.Type == t.Type, _ =>
	{
		if (_draft is Draft d)
		{
			d.Now = RegText.As(d.Now, t.Type);
			d.Bad = false;
			Show("edit");
		}
	})).ToArray());

	internal void Save() => Save(anyway: false);

	private void Save(bool anyway)
	{
		if (_draft is not Draft d || _save is { IsEnabled: false })
		{
			return;
		}
		if (d.Key)
		{
			string at = d.Path + "\\" + d.Name;
			Off(() => RegKeys.Exists(at), there =>
			{
				if (there)
				{
					Say("There is a key \"" + d.Name + "\" already.");
					return;
				}
				Do("New key " + d.Name, () => new[] { RegStep.Key(at, new RegBranch(d.Name)) }, delegate
				{
					Show("");
					Go(at);
				}, d);
			});
			return;
		}
		RegVal now = d.Now with { Name = d.Name };
		string called = "\"" + RegText.NameOf(d.Name) + "\"";
		Off(() => RegKeys.Value(d.Path, d.Name, out _), is_ =>
		{
			if (d.Old == null && is_ != null && !anyway)
			{
				if (d.Name.Length > 0)
				{
					Say("There is a value " + called + " already.");
					return;
				}
				Ask(called + " has been set since you opened it, to " + RegText.Show(is_, 80) + ". Write yours over it?", ("Write it", () => Save(anyway: true)));
				return;
			}
			else if (d.Old != null && !d.Old.Same(is_) && !anyway)
			{
				Ask(is_ == null ? called + " has been deleted since you opened it. Write it again?" : called + " has changed since you opened it, to " + RegText.Show(is_, 80) + ". Write yours over it?", ("Write it", () => Save(anyway: true)));
				return;
			}
			Do((d.Old == null ? "New value " : "Change ") + called, () => new[] { RegStep.Value(d.Path, d.Name, now) }, delegate
			{
				Show("");
				_want = d.Name;
				Load(again: true);
				_list.Keys.Focus();
			}, d);
		});
	}

	// ----- names

	private void RenameValue()
	{
		if (_list.Focused == null || _values.One(_list.Focused) is not RegVal v || v.Name.Length == 0)
		{
			return;
		}
		_list.Edit(_values.IndexOf(v.Name), v.Name, to => RenameValue(v, to));
	}

	internal void RenameValue(RegVal v, string to)
	{
		string path = _path;
		if (to.Length == 0)
		{
			Say("A value needs a name. The one without a name is the default value of the key.");
			return;
		}
		Off(() => !to.Equals(v.Name, StringComparison.OrdinalIgnoreCase) && RegKeys.Value(path, to, out _) != null, there =>
		{
			if (there)
			{
				Say("There is a value \"" + to + "\" already.");
				return;
			}
			Do("Rename \"" + v.Name + "\" to \"" + to + "\"", () => RegKeys.Value(path, v.Name, out _) is RegVal now ? new[] { RegStep.Value(path, v.Name, null), RegStep.Value(path, to, now with { Name = to }) } : Array.Empty<RegStep>(), delegate
			{
				_want = to;
				Load(again: true);
			});
		});
	}

	private void RenameKey()
	{
		if (RegKeys.Fixed(_path))
		{
			Say("Windows needs this key under its name.");
		}
		else if (_tree.Find(_path) is RegTree.Node n && _tree.IndexOf(n) is int row && row >= 0)
		{
			_keys.Edit(row, n.Name, RenameKey);
		}
	}

	internal void RenameKey(string to)
	{
		string path = _path;
		if (RegMove.Named(to) is string wrong)
		{
			Say(wrong);
			return;
		}
		if (!RegKeys.Fixed(path))
		{
			Do("Rename key " + RegKeys.NameOf(path) + " to " + to, () => new[] { RegStep.Renamed(path, to) });
		}
	}

	// ----- deleting

	internal void DeleteValues()
	{
		List<RegVal> all = Picked();
		string path = _path;
		if (all.Count == 0)
		{
			return;
		}
		string what = all.Count == 1 ? "\"" + RegText.NameOf(all[0].Name) + "\"" : all.Count + " values";
		Ask("Delete " + (all.Count == 1 ? "the value " + what : what) + "? Undo brings " + (all.Count == 1 ? "it" : "them") + " back.", ("Delete", delegate
		{
			Do("Delete " + what, () => all.Select(v => RegStep.Value(path, v.Name, null)));
		}));
	}

	internal const long LargeBranch = 5L * 1024L * 1024L;

	internal void DeleteKey()
	{
		string path = _path, name = RegKeys.NameOf(path);
		if (RegKeys.Fixed(path))
		{
			Say("Windows needs this key. It is not deleted here.");
			return;
		}
		Off(() =>
		{
			List<string> unread = new List<string>();
			RegBranch? b = RegKeys.Branch(path, unread, out int e);
			return (e, unread, link: b != null && RegKeys.HoldsLink(b), size: b?.Size() ?? default, back: RegKeys.Refused(path, null, b) == null);
		}, r =>
		{
			if (r.e != 0)
			{
				Say(Sentence(RegKeys.Why(r.e)) + ".");
				return;
			}
			if (r.link)
			{
				Say("There is a link to another key in it. Links are not changed here.", 7.0);
				return;
			}
			if (r.unread.Count > 0)
			{
				Say(RegText.Many(r.unread.Count, "key", "keys") + " below it cannot be read with your rights, so they could not be put back. Nothing was deleted.", 8.0);
				return;
			}
			bool large = r.size.Bytes > LargeBranch;
			string holds = r.size.Keys + r.size.Values == 0 ? "It is empty." : "It holds " + RegText.Many(r.size.Keys, "key", "keys") + " and " + RegText.Many(r.size.Values, "value", "values") + (large ? ", " + RegText.Size(r.size.Bytes) : "") + ".";
			Ask("Delete the key \"" + name + "\"? " + holds + (large ? " A .reg file of it is written first." : "") + (r.back ? " Undo brings it back." : " You may not make keys in the one above it, so with your rights Undo does not bring it back.") + (RegKeys.Warning(path) is string w ? " " + w : ""), ("Delete", delegate
			{
				if (!large)
				{
					Do("Delete key " + name, () => new[] { RegStep.Key(path, null) });
					return;
				}
				Off(() => ExportFirst(path), f =>
				{
					if (f.Error != null)
					{
						Say("Its copy could not be written, so nothing was deleted: " + f.Error, 8.0);
						return;
					}
					Do("Delete key " + name, () => new[] { RegStep.Key(path, null) }, () => Say("Deleted. A copy lies in " + f.File, 8.0));
				});
			}));
		});
	}

	internal static (string? File, string? Error) ExportFirst(string path)
	{
		try
		{
			string folder = Path.Combine(RegJournal.Folder, "exports");
			Directory.CreateDirectory(folder);
			string file = Path.Combine(folder, Safe(RegKeys.NameOf(path)) + " " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture) + ".reg");
			int e = RegFile.Export(path, file, new List<string>());
			return e == 0 ? (file, null) : (null, RegKeys.Why(e));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return (null, ex.Message);
		}
	}

	private static string Safe(string name)
	{
		string s = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim(' ', '.');
		return s.Length == 0 ? "key" : s.Length > 80 ? s.Substring(0, 80) : s;
	}

	// ----- files

	private const string Kinds = "Registry files (*.reg)|*.reg|Scripts for PowerShell (*.ps1)|*.ps1|Commands for reg.exe (*.cmd)|*.cmd";

	private void ExportKey() => AskExport(_path, null);

	private void ExportValues()
	{
		List<RegVal> all = Picked();
		if (all.Count > 0)
		{
			AskExport(_path, all);
		}
	}

	private void AskExport(string path, List<RegVal>? only)
	{
		Microsoft.Win32.SaveFileDialog f = new Microsoft.Win32.SaveFileDialog { Title = "Export " + (only == null ? RegKeys.Short(path) : RegText.Many(only.Count, "value", "values") + " of " + RegKeys.Short(path)), FileName = Safe(only is { Count: 1 } && only[0].Name.Length > 0 ? only[0].Name : RegKeys.NameOf(path)) + ".reg", Filter = Kinds, AddExtension = true };
		if (f.ShowDialog(this) == true)
		{
			Export(path, f.FileName, only);
		}
	}

	private int _writing;   // how many files are being written at this moment

	private bool _leaving;

	internal static ManualResetEventSlim? QaHold;   // a test holds the writing up with it

	internal static bool? QaAlone;

	// Nobody would be told that the file is not there. And as administrator this process ends with its window, in the middle of it.
	protected override bool MayClose()
	{
		if (Naming)
		{
			// (before the old key begins to go that is at once)
			_goings.ForEach(g => g.Cancel());
			(_leaving, _unread) = (true, false);
			Say("A key is just getting its new name. The window closes when that is done.");
			return false;
		}
		if (_goings.Count > 0 && (QaAlone ?? ToolRun.On))
		{
			// (a key would be left half deleted, or half put back)
			(_leaving, _unread) = (true, false);
			Say("The registry is just being changed. The window closes when that is done.");
			return false;
		}
		if (Volatile.Read(ref _writing) == 0)
		{
			return true;
		}
		if (!_leaving)
		{
			Ask("A file is still being written. It would not be kept.", ("Close anyway", delegate
			{
				_leaving = true;
				_closed.Cancel();
				Close();   // (when it has ended meanwhile. Otherwise its end closes the window, and nothing of it is left behind)
			}));
		}
		return false;
	}

	// The ending of the name says what is written.
	internal void Export(string path, string file, List<RegVal>? only = null)
	{
		Interlocked.Increment(ref _writing);
		Off(() =>
		{
			List<string> unread = new List<string>();
			int left = 0, e = 0;
			try
			{
				QaHold?.Wait(5000);
				if (Path.GetExtension(file).ToLowerInvariant() is var kind && kind is ".ps1" or ".cmd" or ".bat")
				{
					e = RegFile.Script(path, file, kind == ".ps1", only, unread, out left, _closed.Token);
				}
				else if (only == null)
				{
					e = RegFile.Export(path, file, unread, _closed.Token);
				}
				else
				{
					File.WriteAllText(file, "Windows Registry Editor Version 5.00\r\n\r\n[" + path + "]\r\n" + string.Concat(only.Select(RegFile.Line)) + "\r\n", RegFile.Plain);
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				return (e, unread, left, wrong: ex.Message);
			}
			finally
			{
				Interlocked.Decrement(ref _writing);
			}
			return (e, unread, left, wrong: "");
		}, r =>
		{
			if (_leaving)
			{
				Close();
				return;
			}
			Say(r.wrong.Length > 0 ? "Nothing was written: " + r.wrong : r.e != 0 ? "Nothing was written: " + RegKeys.Why(r.e) + "." : Path.GetFileName(file) + " is written." + (r.unread.Count > 0 ? " " + RegText.Many(r.unread.Count, "key", "keys") + " could not be read with your rights and " + (r.unread.Count == 1 ? "is" : "are") + " not in it." : "")
				+ (r.left > 0 ? " " + RegText.Many(r.left, "value does", "values do") + " not fit into such commands and " + (r.left == 1 ? "is" : "are") + " only named in it. A .reg file can hold " + (r.left == 1 ? "it." : "them.") : ""), r.unread.Count > 0 || r.left > 0 || r.wrong.Length > 0 ? 9.0 : 4.0);
		});
	}

	private void AskImport()
	{
		Microsoft.Win32.OpenFileDialog f = new Microsoft.Win32.OpenFileDialog { Title = "Look at a registry file", Filter = "Registry files (*.reg)|*.reg|All files|*.*", CheckFileExists = true };
		if (f.ShowDialog(this) == true)
		{
			ShowImport(f.FileName);
		}
	}

	private sealed record Coming(string File, RegFile.Read_ Read, List<RegOther> Rows);

	private Coming? _coming;

	// Reads the file and shows what it would change. Nothing is written yet.
	internal void ShowImport(string file) => Off(() =>
	{
		RegFile.Read_ r = RegFile.Load(file);
		List<RegFile.Wish> placed = new List<RegFile.Wish>();
		List<RegStep> steps = r.IsReg ? RegJournal.Plan(r.Wishes, placed) : new List<RegStep>();
		return new Coming(file, r, RegDiff.Preview(placed, steps));
	}, c =>
	{
		if (!c.Read.IsReg)
		{
			Say(Path.GetFileName(file) + " is not a registry file.");
			return;
		}
		_coming = c;
		Show("import");
	});

	internal void Import()
	{
		if (_coming is not Coming c)
		{
			return;
		}
		Do("Import " + Path.GetFileName(c.File), () => RegJournal.Plan(c.Read.Wishes), delegate
		{
			_coming = null;
			Show("");
			Say(Path.GetFileName(c.File) + " is in the registry. Undo takes it out again.", 6.0);
		});
	}
}
