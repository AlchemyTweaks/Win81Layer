#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// The launcher's own Run window: a line to type in with the picture of what it means, what one may mean below it, and the same
// commands from before that Windows' own window knows.
internal sealed class RunWindow : SmallApp
{
	private const int Rows = 6;

	private readonly Row[] _rows = new Row[Rows];

	private readonly QuickSearchWindow.Icons _icons;

	private List<string> _past = new List<string>();

	private List<RunOffer> _offers = new List<RunOffer>();

	private TextBox _box = null!;

	private Image _picture = null!;

	private TextBlock _what = null!;

	private FilesButton? _admin;

	private string _typed = "";

	private int _at = -1;

	private bool _asAdmin, _own, _busy;

	private CancellationTokenSource _stop = new CancellationTokenSource();

	// What starts it. (The tests put their own here.)
	internal Func<string, bool, string?> Starter = RunKnown.Start;

	internal RunWindow(StyleKind? kind = null, bool? glass = null, long began = 0) : base("run", "Run", Path.Combine(Environment.SystemDirectory, "rundll32.exe"), 560.0, 404.0, 560.0, 404.0, canEnlarge: false, kind, glass, began)
	{
		_icons = new QuickSearchWindow.Icons(Dispatcher);
		_past = RunPast.All();
		_typed = _past.FirstOrDefault() ?? "";
		Dress();
		Loaded += delegate { BackToWork(); };
	}

	protected override bool CanShrink => false;

	internal static void Open()
	{
		long began = Stopwatch.GetTimestamp();
		if (All<RunWindow>().FirstOrDefault() is RunWindow there)
		{
			there.Front();
			there.BackToWork();
			return;
		}
		new RunWindow(began: began).Present();
	}

	internal static void Rehearse()
	{
		if (!All<RunWindow>().Any())
		{
			Ready(new RunWindow());
		}
	}

	protected override void Fill()
	{
		double edge = Mac ? 16.0 : 14.0, high = Kind switch { StyleKind.Mac => 46.0, StyleKind.Windows11 => 44.0, _ => 40.0 };
		DockPanel page = new DockPanel { Margin = new Thickness(edge, Mac ? 2.0 : Kind == StyleKind.Windows11 ? 4.0 : 14.0, edge, edge) };

		Grid line = new Grid { Height = high };
		line.Children.Add(new Border { Background = L.Field, BorderBrush = L.FieldEdge, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(Kind switch { StyleKind.Mac => 13.0, StyleKind.Windows11 => 7.0, StyleKind.Windows7 => 3.0, _ => 0.0 }) });
		_picture = new Image { Width = 24.0, Height = 24.0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12.0, 0.0, 0.0, 0.0), IsHitTestVisible = false, Source = AppArt.Of("run", 32) };
		RenderOptions.SetBitmapScalingMode(_picture, BitmapScalingMode.HighQuality);
		line.Children.Add(_picture);
		TextBlock cue = Text("Program, folder, document or address", 15.5, L.Ink2);
		(cue.Margin, cue.IsHitTestVisible, cue.VerticalAlignment) = (new Thickness(48.0, 0.0, 12.0, 1.0), false, VerticalAlignment.Center);
		_box = new TextBox { Text = _typed, Background = Brushes.Transparent, BorderThickness = default, Foreground = L.Ink, CaretBrush = L.Ink, SelectionBrush = L.Accent, MinHeight = 0.0, FontSize = 15.5, FontFamily = L.Face.FontFamily, Padding = default, Margin = new Thickness(46.0, 0.0, 12.0, 1.0), VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 2000 };
		AutomationProperties.SetName(_box, "What to open");
		cue.Visibility = _typed.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
		_box.TextChanged += delegate
		{
			cue.Visibility = _box.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
			if (!_own)
			{
				_typed = _box.Text;
				_at = -1;
				Offer();
			}
		};
		line.Children.Add(cue);
		line.Children.Add(_box);
		DockPanel.SetDock(line, Dock.Top);
		page.Children.Add(line);

		_what = Text("", 12.0, L.Ink2);
		(_what.Margin, _what.Height) = (new Thickness(4.0, 7.0, 4.0, 7.0), 16.0);
		DockPanel.SetDock(_what, Dock.Top);
		page.Children.Add(_what);

		DockPanel foot = new DockPanel { LastChildFill = false, Margin = new Thickness(0.0, 12.0, 0.0, 0.0) };
		FilesButton open = new FilesButton(L, 0, "Open", "Open what is written (Enter)", delegate { Go(_asAdmin); }) { On = true, MinWidth = 96.0 }, browse = new FilesButton(L, 0, "Browse\u2026", "Look for a program or a file", Browse) { MinWidth = 96.0, Margin = new Thickness(0.0, 0.0, 6.0, 0.0) };
		DockPanel.SetDock(open, Dock.Right);
		DockPanel.SetDock(browse, Dock.Right);
		foot.Children.Add(open);
		foot.Children.Add(browse);
		if (InteractiveProcessLauncher.Elevated)
		{
			TextBlock all = Text("Everything here starts with administrator rights", 12.0, L.Ink2);
			all.Margin = new Thickness(4.0, 0.0, 0.0, 0.0);
			foot.Children.Add(all);
			_admin = null;
		}
		else
		{
			_admin = new FilesButton(L, 0xEA18, "As administrator", "Start it as administrator (Ctrl+Shift+Enter)", delegate
			{
				_asAdmin = !_asAdmin;
				_admin!.On = _asAdmin;
			}) { On = _asAdmin };
			foot.Children.Add(_admin);
		}
		DockPanel.SetDock(foot, Dock.Bottom);
		page.Children.Add(foot);

		StackPanel list = new StackPanel();
		for (int i = 0; i < Rows; i++)
		{
			list.Children.Add(_rows[i] = new Row(this, i));
		}
		page.Children.Add(Pane(list, default));
		Host.Children.Add(page);
		Show_();
		Offer();
	}

	protected override void BackToWork()
	{
		_box.Focus();
		_box.SelectAll();
	}

	protected override void Over()
	{
		_stop.Cancel();
		_icons.Forget();
		RunKnown.Forget();
	}

	protected override bool Pressed(Key key, bool ctrl, bool shift, bool alt)
	{
		switch (key)
		{
		case Key.Enter:
			Go(_asAdmin || ctrl && shift);
			return true;
		case Key.Escape:
			Close();
			return true;
		case Key.Down when !alt:
			Choose(_at + 1);
			return true;
		case Key.Up when !alt:
			Choose(_at - 1);
			return true;
		case Key.Tab when !ctrl && !alt && !shift && _box.IsKeyboardFocused && _offers.Count > 0 && !_offers[Math.Max(0, _at)].Text.Equals(_box.Text, StringComparison.OrdinalIgnoreCase):
			Take(_offers[Math.Max(0, _at)]);
			return true;
		case Key.Delete when shift && _at >= 0 && _at < _offers.Count && _offers[_at].Past:
			Drop(_offers[_at]);
			return true;
		}
		return false;
	}

	// ----- what one may mean

	private async void Offer()
	{
		_stop.Cancel();
		CancellationTokenSource mine = _stop = new CancellationTokenSource();
		string typed = _typed;
		bool first = _offers.Count == 0;
		(List<RunOffer> Offers, RunTarget To) found;
		try
		{
			// (as the window opens the last command stands in it, marked: what is offered is everything that was used lately)
			bool fresh = first && typed == _past.FirstOrDefault();
			found = await Task.Run(() => (RunKnown.Offers(fresh ? "" : typed, _past, Rows, mine.Token), RunKnown.Find(typed)), mine.Token);
		}
		catch (OperationCanceledException)
		{
			return;
		}
		catch (Exception ex)
		{
			Logger.Log("Run: " + ex.Message);
			return;
		}
		if (mine.IsCancellationRequested || IsOver)
		{
			return;
		}
		_offers = found.Offers;
		Show_();
		Tell(found.To);
	}

	private void Show_()
	{
		for (int i = 0; i < Rows; i++)
		{
			_rows[i].Put(i < _offers.Count ? _offers[i] : null, i == _at);
		}
	}

	private void Tell(RunTarget t)
	{
		_what.Foreground = L.Ink2;
		_what.Text = t.Kind switch
		{
			RunKind.Nothing => "Type what to open, or choose below",
			RunKind.Unknown => _offers.Count > 0 && _offers[0].Text.StartsWith(_typed.Trim(), StringComparison.OrdinalIgnoreCase) ? "Choose below, or go on typing" : "Nothing is known by this name",
			_ when t.Full.Length > 0 && t.Full[0] != 's' && !t.Title.Equals(Path.GetFileName(t.Full), StringComparison.OrdinalIgnoreCase) => t.Title + "  \u00B7  " + t.Full,
			_ when t.Full.Length > 0 && t.Full[0] != 's' => t.Full,
			_ => t.Title
		};
		if (t.Kind is RunKind.Nothing or RunKind.Unknown || (t.Full.Length == 0 && t.Kind != RunKind.Web))
		{
			_picture.Source = AppArt.Of("run", 32);
			return;
		}
		string of = _box.Text;
		_icons.Get(t.Kind == RunKind.Web ? "link.url" : t.Full, t.Kind == RunKind.Folder && !t.Full.StartsWith("shell:", StringComparison.OrdinalIgnoreCase), p =>
		{
			if (_box.Text == of && p != null)
			{
				_picture.Source = p;
			}
		}, t.Kind is RunKind.Program or RunKind.Page || t.Full.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ? t.Title : null);
	}

	private void Write(string text)
	{
		_own = true;
		_box.Text = text;
		_box.CaretIndex = text.Length;
		_own = false;
	}

	// The arrows walk through what is offered; above the first stands again what was typed.
	private void Choose(int to)
	{
		if (_offers.Count == 0)
		{
			return;
		}
		_at = Math.Clamp(to, -1, _offers.Count - 1);
		Write(_at < 0 ? _typed : _offers[_at].Text);
		Show_();
		Now();
	}

	private async void Now()
	{
		string text = _box.Text;
		RunTarget t = await Task.Run(() => RunKnown.Find(text));
		if (!IsOver && _box.Text == text)
		{
			Tell(t);
		}
	}

	private void Take(RunOffer o)
	{
		Write(o.Text);
		_typed = o.Text;
		_at = -1;
		_box.Focus();
		Offer();
	}

	private void Drop(RunOffer o)
	{
		RunPast.Remove(o.Text);
		_past = RunPast.All();
		_at = -1;
		Write(_typed = "");
		Offer();
	}

	// ----- and off

	private async void Go(bool admin)
	{
		string text = _box.Text.Trim();
		if (text.Length == 0 || _busy)
		{
			return;
		}
		_busy = true;
		bool known = (await Task.Run(() => RunKnown.Find(text))).Kind != RunKind.Unknown;   // (the network is only asked once it is started)
		if (IsOver)
		{
			return;   // (Esc came first)
		}
		if (known)
		{
			Hide();   // (what is known to be there is not waited for)
		}
		TaskCompletionSource<string?> done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
		ShellLaunch.Run(delegate
		{
			string? why = "It could not be started.";
			try { why = Starter(text, admin); }
			finally { done.TrySetResult(why); }
		});
		string? no = await done.Task;
		_busy = false;
		if (IsOver)
		{
			return;
		}
		if (no == null)
		{
			_ = Task.Run(() => RunPast.Add(text));
			Close();
			return;
		}
		if (!IsVisible)
		{
			Show();
			Activate();
		}
		_stop.Cancel();   // (what is still being looked up would write over the reason)
		_what.Text = no;
		_what.Foreground = L.Ink;
		BackToWork();
	}

	private void Browse()
	{
		Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog { Title = "Browse", Filter = "Programs|*.exe;*.com;*.bat;*.cmd;*.msc;*.cpl;*.lnk|All files|*.*", CheckFileExists = true, DereferenceLinks = false };
		if (dlg.ShowDialog(this) == true)
		{
			_typed = dlg.FileName.Contains(' ') ? "\"" + dlg.FileName + "\"" : dlg.FileName;
			Write(_typed);
			_at = -1;
			_box.Focus();
			Offer();
		}
	}

	private sealed class Row : Border
	{
		private readonly RunWindow _of;

		private readonly Image _icon = new Image { Width = 20.0, Height = 20.0, Margin = new Thickness(10.0, 0.0, 12.0, 0.0), VerticalAlignment = VerticalAlignment.Center };

		private readonly TextBlock _name, _title, _past;

		private RunOffer? _offer;

		private bool _chosen;

		internal Row(RunWindow of, int index)
		{
			_of = of;
			Height = 34.0;
			Margin = new Thickness(4.0, index == 0 ? 4.0 : 0.0, 4.0, index == Rows - 1 ? 4.0 : 0.0);
			CornerRadius = new CornerRadius(of.Kind switch { StyleKind.Mac => 8.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 2.0, _ => 0.0 });
			Background = Brushes.Transparent;
			RenderOptions.SetBitmapScalingMode(_icon, BitmapScalingMode.HighQuality);
			_name = of.Text("", 13.5, of.L.Ink);
			_title = of.Text("", 12.0, of.L.Ink2);
			_past = new TextBlock { Text = "\uE81C", FontFamily = PcSettingsWindow.Glyphs, FontSize = 11.0, Foreground = of.L.Ink2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8.0, 0.0, 10.0, 0.0), ToolTip = "Used before (Shift+Delete forgets it)" };
			DockPanel d = new DockPanel();
			DockPanel.SetDock(_icon, Dock.Left);
			DockPanel.SetDock(_past, Dock.Right);
			DockPanel.SetDock(_title, Dock.Right);
			(_title.MaxWidth, _title.Margin) = (230.0, new Thickness(12.0, 0.0, 4.0, 0.0));
			d.Children.Add(_icon);
			d.Children.Add(_past);
			d.Children.Add(_title);
			d.Children.Add(_name);
			Child = d;
			MouseEnter += delegate { Paint(); };
			MouseLeave += delegate { Paint(); };
			MouseLeftButtonUp += delegate
			{
				if (_offer != null)
				{
					_of.Take(_offer);
				}
			};
			MouseLeftButtonDown += (_, e) =>
			{
				if (e.ClickCount == 2 && _of._box.Text.Length > 0)
				{
					e.Handled = true;
					_of.Go(_of._asAdmin);
				}
			};
		}

		internal bool QaIcon => _icon.Source != null;

		internal void Put(RunOffer? o, bool chosen)
		{
			_chosen = chosen;
			if (o != _offer)
			{
				_offer = o;
				Child.Visibility = o == null ? Visibility.Collapsed : Visibility.Visible;
				if (o != null)
				{
					(_name.Text, _title.Text) = (o.Text, o.Title.Equals(o.Text, StringComparison.OrdinalIgnoreCase) ? "" : o.Title);
					_past.Visibility = o.Past ? Visibility.Visible : Visibility.Hidden;
					AutomationProperties.SetName(this, o.Text + ", " + o.Title);
					_icon.Source = null;
					bool web = o.Picture.Length == 0 && o.Text.Contains("://", StringComparison.Ordinal), folder = o.Title == "Folder";
					if (o.Picture.Length == 0 && !web)
					{
						_icon.Source = AppArt.Of("app", 32);
					}
					else
					{
						_of._icons.Get(web ? "link.url" : o.Picture, folder, p =>
						{
							if (ReferenceEquals(_offer, o))
							{
								_icon.Source = p;
							}
						}, web || folder || (o.Title.Length == 0 && !o.Picture.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) ? null : o.Title);
					}
				}
			}
			Paint();
		}

		private void Paint()
		{
			FilesLook l = _of.L;
			bool on = _chosen && _offer != null;
			Background = on ? l.Picked : IsMouseOver && _offer != null ? l.Row : Brushes.Transparent;
			_name.Foreground = on ? l.PickedInk : l.Ink;
			_title.Foreground = _past.Foreground = on ? l.PickedInk2 : l.Ink2;
		}
	}

	// ----- QA

	internal string QaLine => _box.Text;

	internal string QaWhat => _what.Text;

	internal string[] QaOffers => _offers.Select(o => o.Text).ToArray();

	internal bool QaPictures => _rows.Take(_offers.Count).All(r => r.QaIcon) && _picture.Source != null;

	internal void QaType(string text)
	{
		_box.Text = text;
		_box.CaretIndex = text.Length;
	}

	internal bool QaPress(Key key, bool ctrl = false, bool shift = false) => Pressed(key, ctrl, shift, false);

	internal string QaPlace() => string.Join(" ", _rows.Take(1).Concat(_rows.Skip(Rows - 1)).Select(r => r.TransformToAncestor((Visual)Content).TransformBounds(new Rect(r.RenderSize)).ToString()));
}
